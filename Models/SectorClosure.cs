using System.Runtime.Serialization;

namespace Models;

/// <summary>Zatvoren sektor: od slota FromSlot do slota ToSlot, uključivo.</summary>
[DataContract]
public sealed record SectorClosure
{
    [DataMember] public int SectorX { get; init; }
    [DataMember] public int SectorY { get; init; }

    // Zatvaranje počinje od sljedećeg slota (tekući + 1), pa dron koji je
    // u tom trenutku u sektoru stigne da ga napusti.
    [DataMember] public long FromSlot { get; init; }
    [DataMember] public long ToSlot { get; init; }

    [DataMember] public DateTime CreatedAtUtc { get; init; }

    public bool Covers(long slot) => slot >= FromSlot && slot <= ToSlot;
}