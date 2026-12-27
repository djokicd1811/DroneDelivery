using System;
using System.Collections.Generic;
using System.Fabric;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Common;
using Microsoft.ServiceFabric.Data;
using Microsoft.ServiceFabric.Data.Collections;
using Microsoft.ServiceFabric.Services.Communication.Runtime;
using Microsoft.ServiceFabric.Services.Remoting.Runtime;
using Microsoft.ServiceFabric.Services.Runtime;
using Models;

namespace AirspaceService
{
    /// <summary>
    /// Rezervacije (sektor, slot) i zatvaranja za sektore ove particije.
    ///
    /// Zatvaranja se čuvaju po sektoru (jedan ključ = jedan sektor). Rezervacija
    /// taj ključ čita (dijeljeni lock), a zatvaranje ga upisuje (ekskluzivni lock),
    /// pa rezervacija ne može "promaći" pored zatvaranja koje je u toku.
    /// </summary>
    internal sealed class AirspaceService : StatefulService, IAirspaceService
    {
        private readonly SlotClock _clock;

        public AirspaceService(StatefulServiceContext context)
            : base(context)
        {
            _clock = new SlotClock(context);
        }

        protected override IEnumerable<ServiceReplicaListener> CreateServiceReplicaListeners() =>
            this.CreateServiceRemotingReplicaListeners();

        // ---------- Rezervacije ----------

        public Task<OperationResult> ReserveAsync(string txId, SlotReservation reservation) =>
            RunOnceAsync(txId, async tx =>
            {
                if (!World.IsInGrid(reservation.SectorX, reservation.SectorY))
                    return OperationResult.Fail(ErrorCode.InvalidDestination, "sektor je van mreže");

                var closures = await ClosuresAsync();
                var sector = await closures.TryGetValueAsync(
                    tx, World.SectorId(reservation.SectorX, reservation.SectorY));
                if (sector.HasValue && sector.Value.Any(c => c.Covers(reservation.Slot)))
                    return OperationResult.Fail(ErrorCode.SectorClosed, "sektor je zatvoren");

                var reservations = await ReservationsAsync();
                var taken = await reservations.TryGetValueAsync(tx, reservation.Key, LockMode.Update);
                if (taken.HasValue)
                    return taken.Value.OrderId == reservation.OrderId
                        ? OperationResult.Ok()
                        : OperationResult.Fail(ErrorCode.SlotTaken, "slot je zauzet");

                await reservations.AddAsync(tx, reservation.Key, reservation);
                return OperationResult.Ok();
            });

        public Task<OperationResult> ReleaseAsync(string txId, SlotReservation reservation) =>
            RunOnceAsync(txId, async tx =>
            {
                var reservations = await ReservationsAsync();
                var held = await reservations.TryGetValueAsync(tx, reservation.Key, LockMode.Update);
                if (held.HasValue && held.Value.OrderId == reservation.OrderId)
                    await reservations.TryRemoveAsync(tx, reservation.Key);
                return OperationResult.Ok();
            });

        // ---------- Zatvaranje sektora ----------

        public async Task<bool> IsClosedAsync(int x, int y, long slot)
        {
            var closures = await ClosuresAsync();
            using var tx = StateManager.CreateTransaction();
            var sector = await closures.TryGetValueAsync(tx, World.SectorId(x, y));
            return sector.HasValue && sector.Value.Any(c => c.Covers(slot));
        }

        public async Task<OperationResult> CloseSectorAsync(int x, int y, int durationSlots)
        {
            if (!World.IsInGrid(x, y) || durationSlots < 1)
                return OperationResult.Fail(ErrorCode.InvalidState, "neispravan sektor ili trajanje");

            var closures = await ClosuresAsync();
            var reservations = await ReservationsAsync();
            var outbox = await OutboxAsync();
            int sectorId = World.SectorId(x, y);

            using var tx = StateManager.CreateTransaction();
            var sector = await closures.TryGetValueAsync(tx, sectorId, LockMode.Update);

            long from = _clock.Current + 1;
            var closure = new SectorClosure
            {
                SectorX = x,
                SectorY = y,
                FromSlot = from,
                ToSlot = from + durationSlots - 1,
                CreatedAtUtc = DateTime.UtcNow
            };
            var all = (sector.HasValue ? sector.Value : Array.Empty<SectorClosure>())
                .Append(closure).ToArray();

            // Prvo upis (čeka da rezervacije u toku završe), pa tek onda čitanje rezervacija.
            await closures.SetAsync(tx, sectorId, all);

            var affected = (await ReadAllAsync(tx, reservations))
                .Where(r => r.SectorX == x && r.SectorY == y && closure.Covers(r.Slot))
                .Select(r => r.OrderId)
                .Distinct()
                .ToList();

            // Outbox u istoj transakciji: obavještenje ne može da se izgubi.
            foreach (var orderId in affected)
            {
                var notice = new StormNotice
                {
                    NoticeId = StormNotice.MakeId(orderId, sectorId, from),
                    OrderId = orderId,
                    SectorX = x,
                    SectorY = y,
                    FromSlot = closure.FromSlot,
                    ToSlot = closure.ToSlot,
                    CreatedAtUtc = closure.CreatedAtUtc
                };
                await outbox.SetAsync(tx, notice.NoticeId, notice);
            }

            await tx.CommitAsync();
            return OperationResult.Ok(affected.Count.ToString());
        }

        // Šalje obavještenja iz outbox-a; briše ih tek kad orkestrator potvrdi.
        protected override async Task RunAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var outbox = await OutboxAsync();
                    StormNotice[] pending;
                    using (var tx = StateManager.CreateTransaction())
                        pending = await ReadAllAsync(tx, outbox);

                    foreach (var notice in pending)
                    {
                        var result = await Proxies.Orchestrator(notice.OrderId).NotifyStormAsync(notice);
                        if (!result.Success) continue;

                        using var tx = StateManager.CreateTransaction();
                        await outbox.TryRemoveAsync(tx, notice.NoticeId);
                        await tx.CommitAsync();
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    ServiceEventSource.Current.ServiceMessage(Context, "Outbox: {0}", e.Message);
                }
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }

        // ---------- Čitanje ----------

        public async Task<SlotReservation[]> GetReservationsAsync()
        {
            var reservations = await ReservationsAsync();
            using var tx = StateManager.CreateTransaction();
            return await ReadAllAsync(tx, reservations);
        }

        public async Task<SectorClosure[]> GetClosuresAsync()
        {
            var closures = await ClosuresAsync();
            using var tx = StateManager.CreateTransaction();
            return (await ReadAllAsync(tx, closures)).SelectMany(c => c).ToArray();
        }

        // ---------- Pomoćne metode ----------

        private Task<IReliableDictionary<string, SlotReservation>> ReservationsAsync() =>
            StateManager.GetOrAddAsync<IReliableDictionary<string, SlotReservation>>("reservations");

        private Task<IReliableDictionary<int, SectorClosure[]>> ClosuresAsync() =>
            StateManager.GetOrAddAsync<IReliableDictionary<int, SectorClosure[]>>("closures");

        private Task<IReliableDictionary<string, StormNotice>> OutboxAsync() =>
            StateManager.GetOrAddAsync<IReliableDictionary<string, StormNotice>>("outbox");

        private static async Task<T[]> ReadAllAsync<TKey, T>(
            ITransaction tx, IReliableDictionary<TKey, T> dictionary)
            where TKey : IComparable<TKey>, IEquatable<TKey>
        {
            var items = new List<T>();
            var enumerator = (await dictionary.CreateEnumerableAsync(tx)).GetAsyncEnumerator();
            while (await enumerator.MoveNextAsync(CancellationToken.None))
                items.Add(enumerator.Current.Value);
            return items.ToArray();
        }

        // Provjera txId, izmjena i zapis o obradi su u istoj transakciji.
        private async Task<OperationResult> RunOnceAsync(
            string txId, Func<ITransaction, Task<OperationResult>> operation)
        {
            var processed = await StateManager
                .GetOrAddAsync<IReliableDictionary<string, TxRecord>>("transactions");

            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var tx = StateManager.CreateTransaction();

                    var done = await processed.TryGetValueAsync(tx, txId, LockMode.Update);
                    if (done.HasValue) return done.Value.Result;

                    var result = await operation(tx);
                    await processed.AddAsync(tx, txId, new TxRecord
                    {
                        TxId = txId,
                        Result = result,
                        CompletedAtUtc = DateTime.UtcNow
                    });
                    await tx.CommitAsync();
                    return result;
                }
                catch (TimeoutException) when (attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt));
                }
            }
        }
    }
}
