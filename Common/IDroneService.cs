using Microsoft.ServiceFabric.Services.Remoting;
using Models;

namespace Common;

/// <summary>Dronovi jedne zone. Particija: World.ZoneKey(zoneId).</summary>
public interface IDroneService : IService
{
    /// <summary>Seed: kreira 3 drona u bazi zone ako ih nema (id "z{zona}-d{1..3}").</summary>
    Task<OperationResult> EnsureDronesAsync(int zoneId);

    /// <summary>Korak 2: dodjeljuje slobodan dron (Free -> Assigned).
    /// Value = droneId. Fail(NoFreeDrone) ako nema slobodnog, bez čekanja.</summary>
    Task<OperationResult> AssignDroneAsync(string txId, Guid orderId);

    /// <summary>Kompenzacija koraka 2: Assigned -> Free.</summary>
    Task<OperationResult> ReleaseDroneAsync(string txId, string droneId, Guid orderId);

    /// <summary>Korak 5, PIVOT: Assigned -> InFlight. Upisuje DeliverAfterSlot i
    /// FreeAfterSlot i pokreće tajmer leta. Fail(InvalidState) ako slot startSlot
    /// već teče ili dron nije Assigned za ovu narudžbu.</summary>
    Task<OperationResult> TakeOffAsync(
        string txId, string droneId, Guid orderId, long startSlot, int distance);

    /// <summary>Oluja poslije pivota: dron se odmah vraća u bazu (-> Returning).</summary>
    Task<OperationResult> RecallDroneAsync(string txId, string droneId, Guid orderId);

    Task<Drone?> GetDroneAsync(string droneId);

    /// <summary>Svi dronovi u OVOJ zoni (za status i invariant checker).</summary>
    Task<Drone[]> GetDronesAsync();
}