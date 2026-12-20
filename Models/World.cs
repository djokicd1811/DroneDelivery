using System.Text;

namespace Models;

/// <summary>Pravila svijeta iz specifikacije, na jednom mjestu.</summary>
public static class World
{
    public const int GridSize = 10;     // mreža 10 x 10
    public const int ZoneSize = 5;      // zona (kvadrant) 5 x 5
    public const int ZoneCount = 4;
    public const int DronesPerBase = 3;

    public const decimal BasePrice = 3.00m;       // 3 €
    public const decimal PricePerSector = 0.30m;  // + 0,30 € po sektoru

    // Baze po zonama: zona 0 = gore-lijevo, 1 = desno, 2 = dolje-lijevo, 3 = dolje-desno.
    private static readonly Sector[] Bases =
        { new(2, 2), new(7, 2), new(2, 7), new(7, 7) };

    // ---------- Sektori i zone ----------
    public static bool IsInGrid(int x, int y) =>
        x >= 0 && x < GridSize && y >= 0 && y < GridSize;

    public static int SectorId(int x, int y) => y * GridSize + x;

    public static int ZoneOf(int x, int y) => (x / ZoneSize) + 2 * (y / ZoneSize);

    public static Sector BaseOf(int zoneId) => Bases[zoneId];

    // Ime imenovane particije DroneService-a: "zone0" .. "zone3".
    public static string ZoneKey(int zoneId) => $"zone{zoneId}";

    // ---------- Odredište i ruta ----------
    /// <summary>Vraća null ako je odredište u redu, inače razlog odbijanja.</summary>
    public static string? ValidateDestination(int x, int y)
    {
        if (!IsInGrid(x, y)) return "odredište je van mreže";
        var b = BaseOf(ZoneOf(x, y));
        if (b.X == x && b.Y == y) return "odredište je sektor baze";
        return null;
    }

    /// <summary>Dužina rute d = |Δx| + |Δy| od baze zone odredišta (1 do 4).</summary>
    public static int Distance(int x, int y)
    {
        var b = BaseOf(ZoneOf(x, y));
        return Math.Abs(x - b.X) + Math.Abs(y - b.Y);
    }

    /// <summary>
    /// Ruta od baze do odredišta: prvo po x, pa po y.
    /// Sadrži sve sektore poslije baze, uključujući odredište (bez baze).
    /// </summary>
    public static IReadOnlyList<Sector> Route(int x, int y)
    {
        var error = ValidateDestination(x, y);
        if (error != null) throw new ArgumentException(error);

        var b = BaseOf(ZoneOf(x, y));
        var route = new List<Sector>();
        int cx = b.X, cy = b.Y;
        while (cx != x) { cx += Math.Sign(x - cx); route.Add(new Sector(cx, cy)); }
        while (cy != y) { cy += Math.Sign(y - cy); route.Add(new Sector(cx, cy)); }
        return route;
    }

    public static decimal Price(int d) => BasePrice + d * PricePerSector;

    // ---------- Slotovi ----------
    /// <summary>Slot = ⌊t / T⌋, t u sekundama od Unix epohe (UTC), T trajanje slota.</summary>
    public static long SlotOf(DateTimeOffset utcNow, int slotSeconds) =>
        utcNow.ToUnixTimeSeconds() / slotSeconds;

    /// <summary>Dron je u k-tom sektoru rute (k od 1) u slotu s0 + k - 1.</summary>
    public static long SlotOfKthSector(long s0, int k) => s0 + k - 1;

    /// <summary>Paket je isporučen na kraju slota s0 + d - 1.</summary>
    public static long DeliverAfterSlot(long s0, int d) => s0 + d - 1;

    /// <summary>
    /// Povratak traje d slotova poslije isporuke, pa je dron slobodan
    /// poslije slota s0 + 2d - 1.
    /// </summary>
    public static long FreeAfterSlot(long s0, int d) => s0 + 2L * d - 1;

    // ---------- Ključevi particija (Int64 raspon) ----------
    // Običan GetHashCode() za tekst se u .NET-u mijenja između pokretanja procesa,
    // pa se ne smije koristiti. Ovi su stabilni i ravnomjerno raspoređeni.
    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public static long HashKey(int sectorId) => unchecked((long)Mix((ulong)sectorId));

    public static long HashKey(string text)
    {
        ulong h = 14695981039346656037UL;           // FNV-1a
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            h ^= b;
            h *= 1099511628211UL;
        }
        return unchecked((long)Mix(h));
    }

    public static long HashKey(Guid id) => HashKey(id.ToString("N"));
}