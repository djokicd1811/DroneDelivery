using System.Runtime.Serialization;

namespace Models;

/// <summary>Sektor mreže, koordinate (x, y) od (0,0) do (9,9).</summary>
[DataContract]
public readonly record struct Sector
{
    public Sector(int x, int y) { X = x; Y = y; }

    [DataMember] public int X { get; init; }
    [DataMember] public int Y { get; init; }

    // Jedinstven broj sektora 0..99 (ne serializuje se, računa se).
    public int Id => World.SectorId(X, Y);

    public override string ToString() => $"({X},{Y})";
}