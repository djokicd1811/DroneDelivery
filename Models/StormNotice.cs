using System.Runtime.Serialization;

namespace Models;

/// <summary>
/// Obavještenje orkestratoru da je narudžba pogođena zatvaranjem sektora.
/// AirspaceService ga upiše u "outbox" u ISTOJ transakciji kao zatvaranje,
/// pa se ne može izgubiti pri failover-u. Briše se tek kad orkestrator potvrdi prijem.
/// </summary>
[DataContract]
public sealed record StormNotice
{
    // Ključ u outbox-u. Isto obavještenje poslato dvaput ima isti ključ.
    [DataMember] public string NoticeId { get; init; } = "";

    [DataMember] public Guid OrderId { get; init; }
    [DataMember] public int SectorX { get; init; }
    [DataMember] public int SectorY { get; init; }
    [DataMember] public long FromSlot { get; init; }
    [DataMember] public long ToSlot { get; init; }
    [DataMember] public DateTime CreatedAtUtc { get; init; }

    public static string MakeId(Guid orderId, int sectorId, long fromSlot) =>
        $"{orderId:N}:{sectorId}:{fromSlot}";
}