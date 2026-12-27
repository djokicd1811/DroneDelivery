using System.Runtime.Serialization;

namespace Models;

/// <summary>
/// Trajno stanje sage u DeliveryOrchestrator-u. Orkestrator ga upiše PRIJE poziva
/// svakog koraka i POSLIJE odgovora, pa nova primarna replika nakon failover-a
/// nastavlja tačno odatle. Kompenzacija oslobađa baš ono što je u ReservedSlots.
/// </summary>
[DataContract]
public sealed record SagaState
{
    [DataMember] public Guid OrderId { get; init; }
    [DataMember] public string UserId { get; init; } = "";
    [DataMember] public int DestinationX { get; init; }
    [DataMember] public int DestinationY { get; init; }

    [DataMember] public int Distance { get; init; }   // d, od 1 do 4
    [DataMember] public decimal Price { get; init; }

    [DataMember] public SagaStep Step { get; init; }

    // true dok se vrše kompenzacije (ili povrat poslije oluje).
    [DataMember] public bool Compensating { get; init; }

    // Pokušaj polaska, od 1 do 3 (korak 3 pokušava sa polaskom slot kasnije).
    [DataMember] public int Attempt { get; init; } = 1;

    // Polazni slot s0 trenutnog pokušaja.
    [DataMember] public long StartSlot { get; init; }

    [DataMember] public string? DroneId { get; init; }

    // true dok se oslobađaju slotovi neuspjelog pokušaja (prije sljedećeg polaska).
    [DataMember] public bool Retrying { get; init; }

    // Testni režim: korak koji namjerno otkazuje (0 = nijedan).
    [DataMember] public int FailStep { get; init; }

    // Parovi koje je ova saga stvarno zauzela, po redu rezervacije.
    // Niz, a ne lista: nepromjenljiv je, a DataContract ga bez problema serializuje.
    [DataMember] public SlotReservation[] ReservedSlots { get; init; } = Array.Empty<SlotReservation>();

    // Krajnji ishod i razlog kad je saga gotova (odbijena, otkazana, vraćena...).
    [DataMember] public OrderState? FinalState { get; init; }
    [DataMember] public string? Reason { get; init; }

    [DataMember] public DateTime UpdatedAtUtc { get; init; }

    public SagaState WithReservation(SlotReservation r) =>
        this with { ReservedSlots = ReservedSlots.Append(r).ToArray() };

    // Kompenzacija ide obrnutim redom: poslije oslobođenog para skida se posljednji.
    public SagaState WithoutLastReservation() =>
        this with { ReservedSlots = ReservedSlots[..^1] };

    /// <summary>
    /// Deterministički txId za jednu operaciju: ponovljen poziv ima isti txId,
    /// novi pokušaj polaska ima drugi.
    /// </summary>
    public string TxId(string operation, int index = 0) =>
        $"{OrderId:N}:{operation}:{Attempt}:{index}";
}