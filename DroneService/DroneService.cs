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

namespace DroneService
{
    /// <summary>Dronovi jedne zone (imenovana particija zone0..zone3).</summary>
    internal sealed class DroneService : StatefulService, IDroneService
    {
        private readonly SlotClock _clock;

        public DroneService(StatefulServiceContext context)
            : base(context)
        {
            _clock = new SlotClock(context);
        }

        protected override IEnumerable<ServiceReplicaListener> CreateServiceReplicaListeners() =>
            this.CreateServiceRemotingReplicaListeners();

        // ---------- Seed i čitanje ----------

        public async Task<OperationResult> EnsureDronesAsync(int zoneId)
        {
            if (zoneId < 0 || zoneId >= World.ZoneCount)
                return OperationResult.Fail(ErrorCode.NotFound, "zona ne postoji");

            var drones = await DronesAsync();
            var home = World.BaseOf(zoneId);
            using var tx = StateManager.CreateTransaction();
            for (int i = 1; i <= World.DronesPerBase; i++)
            {
                var id = $"z{zoneId}-d{i}";
                // TryAdd: postojeći dron (i njegovo stanje) se ne dira.
                await drones.TryAddAsync(tx, id, new Drone
                {
                    DroneId = id,
                    ZoneId = zoneId,
                    BaseX = home.X,
                    BaseY = home.Y,
                    State = DroneState.Free
                });
            }
            await tx.CommitAsync();
            return OperationResult.Ok();
        }

        public async Task<Drone?> GetDroneAsync(string droneId)
        {
            var drones = await DronesAsync();
            using var tx = StateManager.CreateTransaction();
            var found = await drones.TryGetValueAsync(tx, droneId);
            return found.HasValue ? found.Value : null;
        }

        public async Task<Drone[]> GetDronesAsync()
        {
            var drones = await DronesAsync();
            var items = new List<Drone>();
            using var tx = StateManager.CreateTransaction();
            var enumerator = (await drones.CreateEnumerableAsync(tx)).GetAsyncEnumerator();
            while (await enumerator.MoveNextAsync(CancellationToken.None))
                items.Add(enumerator.Current.Value);
            return items.OrderBy(d => d.DroneId).ToArray();
        }

        // ---------- Koraci sage ----------

        public Task<OperationResult> AssignDroneAsync(string txId, Guid orderId) =>
            RunOnceAsync(txId, async tx =>
            {
                var drones = await DronesAsync();
                var mine = await LockAllAsync(tx, drones);

                // Narudžba već ima drona: ne dodjeljuj drugog.
                var drone = mine.FirstOrDefault(d => d.ActiveOrderId == orderId);
                if (drone != null) return OperationResult.Ok(drone.DroneId);

                drone = mine.FirstOrDefault(d => d.State == DroneState.Free);
                if (drone == null)
                    return OperationResult.Fail(ErrorCode.NoFreeDrone, "nema slobodnog drona");

                await drones.SetAsync(tx, drone.DroneId,
                    drone with { State = DroneState.Assigned, ActiveOrderId = orderId });
                return OperationResult.Ok(drone.DroneId);
            });

        public Task<OperationResult> ReleaseDroneAsync(string txId, string droneId, Guid orderId) =>
            ChangeDroneAsync(txId, droneId, drone =>
            {
                if (drone.ActiveOrderId != orderId)
                    return (OperationResult.Ok(), null);   // već oslobođen
                if (drone.State != DroneState.Assigned)
                    return Refuse($"dron je u stanju {drone.State}");
                return (OperationResult.Ok(), Freed(drone));
            });

        public Task<OperationResult> TakeOffAsync(
            string txId, string droneId, Guid orderId, long startSlot, int distance) =>
            ChangeDroneAsync(txId, droneId, drone =>
            {
                if (drone.ActiveOrderId != orderId)
                    return Refuse("dron nije dodijeljen ovoj narudžbi");
                if (drone.State == DroneState.InFlight)
                    return (OperationResult.Ok(), null);
                if (drone.State != DroneState.Assigned)
                    return Refuse($"dron je u stanju {drone.State}");
                if (distance < 1 || distance > 4)
                    return Refuse("neispravna dužina rute");
                if (_clock.Current >= startSlot)
                    return Refuse("polazni slot je već počeo");

                return (OperationResult.Ok(), drone with
                {
                    State = DroneState.InFlight,
                    DeliverAfterSlot = World.DeliverAfterSlot(startSlot, distance),
                    FreeAfterSlot = World.FreeAfterSlot(startSlot, distance)
                });
            });

        public Task<OperationResult> RecallDroneAsync(string txId, string droneId, Guid orderId) =>
            ChangeDroneAsync(txId, droneId, drone =>
            {
                if (drone.ActiveOrderId != orderId || drone.State == DroneState.Returning)
                    return (OperationResult.Ok(), null);   // već se vraća ili je u bazi
                if (drone.State != DroneState.InFlight)
                    return Refuse($"dron je u stanju {drone.State}");

                // Povratak traje onoliko slotova koliko je sektora već preletio.
                long now = _clock.Current;
                long distance = drone.FreeAfterSlot!.Value - drone.DeliverAfterSlot!.Value;
                long start = drone.DeliverAfterSlot.Value - distance + 1;
                long flown = Math.Clamp(now - start + 1, 0, distance);

                return (OperationResult.Ok(), drone with
                {
                    State = DroneState.Returning,
                    DeliverAfterSlot = null,
                    FreeAfterSlot = now + flown
                });
            });

        // ---------- Simulacija leta ----------

        // Radi samo na primarnoj replici. Vremena su u stanju, pa nova primarna
        // poslije failover-a nastavlja letove.
        protected override async Task RunAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    foreach (var drone in await GetDronesAsync())
                        await AdvanceAsync(drone);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    ServiceEventSource.Current.ServiceMessage(Context, "Simulacija leta: {0}", e.Message);
                }
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }

        private async Task AdvanceAsync(Drone drone)
        {
            long now = _clock.Current;

            if (drone.State == DroneState.InFlight && now > drone.DeliverAfterSlot)
            {
                var orderId = drone.ActiveOrderId!.Value;

                // Prvo javi orkestratoru, pa tek onda promijeni stanje: ako replika
                // padne između, nova će javiti ponovo (isti txId).
                await Proxies.Orchestrator(orderId)
                    .NotifyDeliveredAsync($"{orderId:N}:delivered:{drone.DroneId}", orderId);

                await UpdateIfAsync(drone, d => d with
                {
                    State = DroneState.Returning,
                    DeliverAfterSlot = null
                });
            }
            else if (drone.State == DroneState.Returning && now > drone.FreeAfterSlot)
            {
                await UpdateIfAsync(drone, Freed);
            }
        }

        /// <summary>Upisuje izmjenu samo ako se dron u međuvremenu nije promijenio
        /// (npr. opozvan je zbog oluje).</summary>
        private async Task UpdateIfAsync(Drone seen, Func<Drone, Drone> change)
        {
            var drones = await DronesAsync();
            using var tx = StateManager.CreateTransaction();
            var current = await drones.TryGetValueAsync(tx, seen.DroneId, LockMode.Update);
            if (!current.HasValue || current.Value != seen) return;
            await drones.SetAsync(tx, seen.DroneId, change(current.Value));
            await tx.CommitAsync();
        }

        // ---------- Pomoćne metode ----------

        private static Drone Freed(Drone d) => d with
        {
            State = DroneState.Free,
            ActiveOrderId = null,
            DeliverAfterSlot = null,
            FreeAfterSlot = null
        };

        private static (OperationResult, Drone?) Refuse(string message) =>
            (OperationResult.Fail(ErrorCode.InvalidState, message), null);

        // Zaključava sve dronove particije, uvijek istim redom (bez deadlock-a).
        private async Task<List<Drone>> LockAllAsync(
            ITransaction tx, IReliableDictionary<string, Drone> drones)
        {
            var locked = new List<Drone>();
            foreach (var id in (await GetDronesAsync()).Select(d => d.DroneId))
            {
                var found = await drones.TryGetValueAsync(tx, id, LockMode.Update);
                if (found.HasValue) locked.Add(found.Value);
            }
            return locked;
        }

        private Task<OperationResult> ChangeDroneAsync(
            string txId, string droneId, Func<Drone, (OperationResult, Drone?)> change) =>
            RunOnceAsync(txId, async tx =>
            {
                var drones = await DronesAsync();
                var found = await drones.TryGetValueAsync(tx, droneId, LockMode.Update);
                if (!found.HasValue)
                    return OperationResult.Fail(ErrorCode.NotFound, "dron ne postoji");

                var (result, updated) = change(found.Value);
                if (updated != null) await drones.SetAsync(tx, droneId, updated);
                return result;
            });

        private Task<IReliableDictionary<string, Drone>> DronesAsync() =>
            StateManager.GetOrAddAsync<IReliableDictionary<string, Drone>>("drones");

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
