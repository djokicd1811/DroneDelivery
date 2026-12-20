namespace Models;

/// <summary>Posljednji završeni korak sage (brojevi odgovaraju koracima iz specifikacije).</summary>
public enum SagaStep
{
    Started = 0,
    OrderCreated = 1,    // korak 1: narudžba kreirana, iznos blokiran
    DroneAssigned = 2,   // korak 2: dron dodijeljen
    SlotsReserved = 3,   // korak 3: svi parovi (sektor, slot) rezervisani
    Charged = 4,         // korak 4: iznos naplaćen
    TakenOff = 5,        // korak 5: polijetanje (PIVOT, poslije ovoga nema kompenzacije)
    Delivered = 6,       // korak 6: isporučeno, dron se vraća
    Finished = 7         // saga je gotova (uspješno, odbijena, otkazana ili vraćena)
}