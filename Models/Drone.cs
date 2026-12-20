using System.Runtime.Serialization;

namespace Models;

/// <summary>
/// Dron kako ga čuva DroneService (jedna particija po zoni).
/// Nepromjenljiv: izmjena se radi sa "with", kao kod Order.
/// </summary>
[DataContract]
public sealed record Drone
{
    // Smislen, predvidiv id (npr. "z0-d1"), a ne Guid. Tada seed.ps1
    // može da se pokrene dvaput, a da ne napravi duple dronove.
    [DataMember] public string DroneId { get; init; } = "";

    // Zona (0 do 3) i baza. Baze su fiksne: (2,2), (7,2), (2,7), (7,7).
    [DataMember] public int ZoneId { get; init; }
    [DataMember] public int BaseX { get; init; }
    [DataMember] public int BaseY { get; init; }

    [DataMember] public DroneState State { get; init; }

    // Najviše jedna aktivna narudžba po dronu (invarijanta 2).
    // Null kad je dron slobodan.
    [DataMember] public Guid? ActiveOrderId { get; init; }

    // Podaci za simulaciju leta. Tajmer živi u memoriji i nestaje kad
    // primarna replika padne, pa se vremena čuvaju u stanju (kao brojevi slotova),
    // a nova primarna replika iz njih nastavlja let.
    //
    // Paket je isporučen na kraju slota s0 + d - 1.
    [DataMember] public long? DeliverAfterSlot { get; init; }

    // Povratak traje d slotova. Dron je slobodan tek kad se vrati u bazu,
    // tj. poslije ovog slota. Null dok dron nije u povratku.
    [DataMember] public long? FreeAfterSlot { get; init; }
}