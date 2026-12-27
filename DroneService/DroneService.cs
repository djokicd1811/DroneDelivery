using System;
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

namespace DroneService
{
    /// <summary>Dronovi jedne zone (imenovana particija zone0..zone3).</summary>
    internal sealed class DroneService : StatefulService, IDroneService
    {
        public DroneService(StatefulServiceContext context)
            : base(context)
        { }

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

        // ---------- Koraci sage (sljedeći zadatak) ----------

        public Task<OperationResult> AssignDroneAsync(string txId, Guid orderId) =>
            throw new NotImplementedException();

        public Task<OperationResult> ReleaseDroneAsync(string txId, string droneId, Guid orderId) =>
            throw new NotImplementedException();

        public Task<OperationResult> TakeOffAsync(
            string txId, string droneId, Guid orderId, long startSlot, int distance) =>
            throw new NotImplementedException();

        public Task<OperationResult> RecallDroneAsync(string txId, string droneId, Guid orderId) =>
            throw new NotImplementedException();

        private Task<IReliableDictionary<string, Drone>> DronesAsync() =>
            StateManager.GetOrAddAsync<IReliableDictionary<string, Drone>>("drones");
    }
}
