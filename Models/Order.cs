using System.Runtime.Serialization;

namespace Models;

/// <summary>
/// Narudžba kako je čuva OrderService.
/// Svi podaci su "init" (nepromjenljivi): izmjena se radi kopijom, npr.
///     var novi = stara with { State = OrderState.Processing };
/// To je obavezno za Reliable Collections: vrijednost iz kolekcije se nikad
/// ne mijenja "na mjestu", nego se u transakciji upiše nova.
/// </summary>
[DataContract]
public sealed record Order
{
    [DataMember] public Guid OrderId { get; init; }
    [DataMember] public string UserId { get; init; } = "";

    // Odredište (sektor). Baza i zona se računaju iz odredišta.
    [DataMember] public int DestinationX { get; init; }
    [DataMember] public int DestinationY { get; init; }

    [DataMember] public OrderState State { get; init; }

    // Razlog uz odbijenu, otkazanu i vraćenu narudžbu (npr. "oluja").
    [DataMember] public string? Reason { get; init; }

    // Cijena: 3 € + d × 0,30 €. Uvijek decimal, nikad double.
    [DataMember] public decimal Price { get; init; }

    // Gdje je novac. Tri brojača, provjerava ih invariant checker.
    [DataMember] public decimal BlockedAmount { get; init; }
    [DataMember] public decimal ChargedAmount { get; init; }
    [DataMember] public decimal RefundedAmount { get; init; }

    [DataMember] public DateTime CreatedAtUtc { get; init; }
}