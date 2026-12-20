using System.Runtime.Serialization;

namespace Models;

/// <summary>
/// Rezervacija jednog para (sektor, slot) za jednu narudžbu.
/// Čuva je AirspaceService. Invarijanta 1: za jedan par postoji najviše jedna.
/// </summary>
[DataContract]
public sealed record SlotReservation
{
    [DataMember] public int SectorX { get; init; }
    [DataMember] public int SectorY { get; init; }
    [DataMember] public long Slot { get; init; }
    [DataMember] public Guid OrderId { get; init; }

    // Ključ u Reliable Dictionary-ju. Jedan ključ = jedan par (sektor, slot),
    // pa dvije rezervacije istog para ne mogu postojati.
    public string Key => MakeKey(SectorX, SectorY, Slot);

    public static string MakeKey(int x, int y, long slot) =>
        $"{World.SectorId(x, y)}:{slot}";
}