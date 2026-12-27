using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Fabric;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Common;
using Microsoft.ServiceFabric.Data.Collections;
using Microsoft.ServiceFabric.Services.Communication.Runtime;
using Microsoft.ServiceFabric.Services.Remoting.Runtime;
using Microsoft.ServiceFabric.Services.Runtime;
using Models;

namespace DeliveryOrchestrator
{
    /// <summary>
    /// Vodi sagu narudžbe. SagaState.Step je posljednji ZAVRŠENI korak. Poslije
    /// failover-a se sljedeći korak ponovi sa istim txId, pa servisi ne rade ništa dvaput.
    /// </summary>
    internal sealed class DeliveryOrchestrator : StatefulService, IDeliveryOrchestrator
    {
        private const int MaxStartAttempts = 3;
        private readonly SlotClock _clock;
        private readonly bool _testMode;
        private readonly ConcurrentDictionary<Guid, bool> _running = new();

        public DeliveryOrchestrator(StatefulServiceContext context)
            : base(context)
        {
            _clock = new SlotClock(context);
            _testMode = TestMode.IsEnabled(context);
        }

        protected override IEnumerable<ServiceReplicaListener> CreateServiceReplicaListeners() =>
            this.CreateServiceRemotingReplicaListeners();

        // ---------- Ulaz ----------

        public async Task<OperationResult> SubmitOrderAsync(OrderRequest request)
        {
            var error = World.ValidateDestination(request.DestinationX, request.DestinationY);
            if (error != null)
                return OperationResult.Fail(ErrorCode.InvalidDestination, error);

            if (request.FailStep != 0 && !_testMode)
                return OperationResult.Fail(ErrorCode.InvalidState, "testni režim nije uključen");

            var orderId = request.DeriveOrderId();
            var sagas = await SagasAsync();
            using var tx = StateManager.CreateTransaction();

            var existing = await sagas.TryGetValueAsync(tx, orderId, LockMode.Update);
            if (existing.HasValue)
            {
                bool same = existing.Value.DestinationX == request.DestinationX
                         && existing.Value.DestinationY == request.DestinationY;
                return same
                    ? OperationResult.Ok(orderId.ToString())
                    : OperationResult.Fail(ErrorCode.InvalidState,
                        "Idempotency-Key je već iskorišten za drugu narudžbu");
            }

            int distance = World.Distance(request.DestinationX, request.DestinationY);
            await sagas.AddAsync(tx, orderId, new SagaState
            {
                OrderId = orderId,
                UserId = request.UserId,
                DestinationX = request.DestinationX,
                DestinationY = request.DestinationY,
                Distance = distance,
                Price = World.Price(distance),
                Step = SagaStep.Started,
                FailStep = request.FailStep,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await tx.CommitAsync();
            return OperationResult.Ok(orderId.ToString());
        }

        public async Task<OperationResult> NotifyDeliveredAsync(string txId, Guid orderId)
        {
            var saga = await GetSagaAsync(orderId);
            if (saga == null || saga.Compensating || saga.Step is not (SagaStep.Charged or SagaStep.TakenOff))
                return OperationResult.Ok();   // gotova ili se više ne isporučuje

            var orders = Proxies.Order(saga.UserId);
            // Ako je replika pala odmah poslije polijetanja, narudžba još nije "u letu".
            Require(await orders.SetStateAsync(
                saga.TxId("state-inflight"), saga.UserId, orderId, OrderState.InFlight));
            Require(await orders.SetStateAsync(
                saga.TxId("state-delivered"), saga.UserId, orderId, OrderState.Delivered));

            await SaveAsync(saga with { Step = SagaStep.Finished, FinalState = OrderState.Delivered });
            return OperationResult.Ok();
        }

        // Otkazivanje i oluja dolaze u kasnijim sedmicama. Fail znači da
        // AirspaceService zadržava obavještenje u outbox-u.
        public Task<OperationResult> CancelOrderAsync(string txId, string userId, Guid orderId) =>
            Task.FromResult(OperationResult.Fail(ErrorCode.InvalidState, "još nije implementirano"));

        public Task<OperationResult> NotifyStormAsync(StormNotice notice) =>
            Task.FromResult(OperationResult.Fail(ErrorCode.InvalidState, "još nije implementirano"));

        // ---------- Čitanje ----------

        public async Task<SagaState?> GetSagaAsync(Guid orderId)
        {
            var sagas = await SagasAsync();
            using var tx = StateManager.CreateTransaction();
            var found = await sagas.TryGetValueAsync(tx, orderId);
            return found.HasValue ? found.Value : null;
        }

        public async Task<SagaState[]> GetAllSagasAsync()
        {
            var sagas = await SagasAsync();
            var items = new List<SagaState>();
            using var tx = StateManager.CreateTransaction();
            var enumerator = (await sagas.CreateEnumerableAsync(tx)).GetAsyncEnumerator();
            while (await enumerator.MoveNextAsync(CancellationToken.None))
                items.Add(enumerator.Current.Value);
            return items.ToArray();
        }

        // ---------- Izvršavanje saga ----------

        protected override async Task RunAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    foreach (var saga in await GetAllSagasAsync())
                    {
                        // Poslije polijetanja čeka se NotifyDeliveredAsync.
                        if (saga.Step is SagaStep.TakenOff or SagaStep.Finished) continue;
                        if (_running.TryAdd(saga.OrderId, true))
                            _ = RunSagaAsync(saga.OrderId, cancellationToken);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    Log($"Petlja saga: {e.Message}");
                }
                await Task.Delay(500, cancellationToken);
            }
        }

        // Izvršava korake jedne sage dok ne stigne do čekanja ili kraja.
        private async Task RunSagaAsync(Guid orderId, CancellationToken cancellationToken)
        {
            try
            {
                var saga = await GetSagaAsync(orderId);
                while (saga != null && saga.Step is not (SagaStep.TakenOff or SagaStep.Finished))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var next = saga.Compensating ? await CompensateAsync(saga) : await ForwardAsync(saga);
                    if (next == null) break;   // još nije vrijeme za polijetanje
                    await SaveAsync(next);
                    saga = next;
                }
            }
            catch (Exception e)
            {
                Log($"Saga {orderId}: {e.Message}");   // sljedeći krug pokušava ponovo
            }
            finally
            {
                _running.TryRemove(orderId, out _);
            }
        }

        private async Task<SagaState?> ForwardAsync(SagaState s)
        {
            var orders = Proxies.Order(s.UserId);
            int zone = World.ZoneOf(s.DestinationX, s.DestinationY);

            switch (s.Step)
            {
                case SagaStep.Started:   // korak 1
                    {
                        if (s.FailStep == 1)
                            return s with { Step = SagaStep.Finished, FinalState = OrderState.Rejected, Reason = Injected(1) };
                        var r = await orders.CreateAndBlockAsync(s.TxId("create"), s.OrderId,
                            s.UserId, s.DestinationX, s.DestinationY, s.Price);
                        return r.Success
                            ? s with { Step = SagaStep.OrderCreated }
                            : s with { Step = SagaStep.Finished, FinalState = OrderState.Rejected, Reason = r.Message };
                    }
                case SagaStep.OrderCreated:   // korak 2
                    {
                        Require(await orders.SetStateAsync(
                            s.TxId("state-processing"), s.UserId, s.OrderId, OrderState.Processing));
                        if (s.FailStep == 2) return Abort(s, OrderState.Rejected, Injected(2));
                        var r = await Proxies.Drone(zone).AssignDroneAsync(s.TxId("assign"), s.OrderId);
                        return r.Success
                            ? s with { Step = SagaStep.DroneAssigned, DroneId = r.Value }
                            : Abort(s, OrderState.Rejected, "nema slobodnog drona");
                    }
                case SagaStep.DroneAssigned:   // korak 3
                    return await ReserveNextAsync(s);

                case SagaStep.SlotsReserved:   // korak 4
                    {
                        if (s.FailStep == 4) return Abort(s, OrderState.Rejected, Injected(4));
                        var r = await orders.ChargeAsync(s.TxId("charge"), s.UserId, s.OrderId);
                        return r.Success
                            ? s with { Step = SagaStep.Charged }
                            : Abort(s, OrderState.Rejected, "naplata nije uspjela");
                    }
                case SagaStep.Charged:   // korak 5, pivot
                    {
                        // Poziv ide nekoliko sekundi prije početka slota s0.
                        if (_clock.SecondsUntil(s.StartSlot) > Math.Min(3, _clock.SlotSeconds / 2.0))
                            return null;

                        if (_clock.Current < s.StartSlot)
                            foreach (var p in s.ReservedSlots)
                                if (await Proxies.Airspace(p.SectorX, p.SectorY)
                                        .IsClosedAsync(p.SectorX, p.SectorY, p.Slot))
                                    return Abort(s, OrderState.Cancelled, "oluja");

                        // Ako je s0 već počeo, DroneService odbija, osim ako je dron
                        // već poletio (isti txId vraća raniji Ok).
                        var r = await Proxies.Drone(zone).TakeOffAsync(
                            s.TxId("takeoff"), s.DroneId!, s.OrderId, s.StartSlot, s.Distance);
                        if (!r.Success)
                            return Abort(s, OrderState.Cancelled, r.Message ?? "polijetanje nije uspjelo");

                        Require(await orders.SetStateAsync(
                            s.TxId("state-inflight"), s.UserId, s.OrderId, OrderState.InFlight));
                        return s with { Step = SagaStep.TakenOff };
                    }
                default:
                    return null;
            }
        }

        // Jedan poziv po prolazu, pa se svaki zauzet slot odmah trajno zapiše.
        private async Task<SagaState> ReserveNextAsync(SagaState s)
        {
            if (s.Retrying)
            {
                if (s.ReservedSlots.Length > 0) return await ReleaseLastAsync(s);
                return s with
                {
                    Retrying = false,
                    Attempt = s.Attempt + 1,
                    StartSlot = Math.Max(s.StartSlot + 1, _clock.Current + 1)
                };
            }

            if (s.StartSlot == 0)
                return s with { StartSlot = _clock.Current + 1 };

            int k = s.ReservedSlots.Length + 1;
            var sector = World.Route(s.DestinationX, s.DestinationY)[k - 1];
            var reservation = new SlotReservation
            {
                SectorX = sector.X,
                SectorY = sector.Y,
                Slot = World.SlotOfKthSector(s.StartSlot, k),
                OrderId = s.OrderId
            };

            // Testni otkaz koraka 3 pada na posljednjem sektoru, pa prethodni
            // slotovi stvarno budu zauzeti i moraju se osloboditi (3 pokušaja).
            var r = s.FailStep == 3 && k == s.Distance
                ? OperationResult.Fail(ErrorCode.InjectedFailure)
                : await Proxies.Airspace(sector.X, sector.Y)
                    .ReserveAsync(s.TxId("reserve", k), reservation);
            if (r.Success)
            {
                var next = s.WithReservation(reservation);
                return k == s.Distance ? next with { Step = SagaStep.SlotsReserved } : next;
            }

            return s.Attempt < MaxStartAttempts
                ? s with { Retrying = true }
                : Abort(s, OrderState.Rejected,
                    r.Code == ErrorCode.InjectedFailure ? Injected(3) :
                    r.Code == ErrorCode.SectorClosed ? "sektor je zatvoren" : "nema slobodnog termina");
        }

        private async Task<SagaState> ReleaseLastAsync(SagaState s)
        {
            var p = s.ReservedSlots[^1];
            Require(await Proxies.Airspace(p.SectorX, p.SectorY)
                .ReleaseAsync(s.TxId("release", s.ReservedSlots.Length), p));
            return s.WithoutLastReservation();
        }

        private static string Injected(int step) => $"namjerni otkaz koraka {step}";

        private static SagaState Abort(SagaState s, OrderState finalState, string reason) =>
            s with { Compensating = true, FinalState = finalState, Reason = reason };

        // Kompenzacije obrnutim redom: povrat, slotovi, dron, blokada.
        private async Task<SagaState> CompensateAsync(SagaState s)
        {
            var orders = Proxies.Order(s.UserId);
            var state = s.FinalState!.Value;

            if (s.Step == SagaStep.Charged)
            {
                // RefundAsync prima samo Cancelled ili Refunded.
                Require(await orders.RefundAsync(s.TxId("refund"), s.UserId, s.OrderId,
                    OrderState.Cancelled, s.Reason!));
                return s with { Step = SagaStep.SlotsReserved, FinalState = OrderState.Cancelled };
            }
            if (s.ReservedSlots.Length > 0)
                return await ReleaseLastAsync(s);
            if (s.DroneId != null)
            {
                Require(await Proxies.Drone(World.ZoneOf(s.DestinationX, s.DestinationY))
                    .ReleaseDroneAsync(s.TxId("release-drone"), s.DroneId, s.OrderId));
                return s with { DroneId = null };
            }
            Require(await orders.ReleaseBlockAsync(
                s.TxId("unblock"), s.UserId, s.OrderId, state, s.Reason!));
            return s with { Step = SagaStep.Finished, Compensating = false };
        }

        // ---------- Pomoćne metode ----------

        private static void Require(OperationResult r)
        {
            if (!r.Success) throw new InvalidOperationException($"{r.Code}: {r.Message}");
        }

        private async Task SaveAsync(SagaState saga)
        {
            var sagas = await SagasAsync();
            using var tx = StateManager.CreateTransaction();
            var current = await sagas.TryGetValueAsync(tx, saga.OrderId, LockMode.Update);
            // Završena saga se ne prepisuje.
            if (current.HasValue && current.Value.Step == SagaStep.Finished) return;
            await sagas.SetAsync(tx, saga.OrderId, saga with { UpdatedAtUtc = DateTime.UtcNow });
            await tx.CommitAsync();
        }

        private void Log(string message) =>
            ServiceEventSource.Current.ServiceMessage(Context, "{0}", message);

        private Task<IReliableDictionary<Guid, SagaState>> SagasAsync() =>
            StateManager.GetOrAddAsync<IReliableDictionary<Guid, SagaState>>("sagas");
    }
}
