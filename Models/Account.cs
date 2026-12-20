using System.Runtime.Serialization;

namespace Models;

/// <summary>
/// Račun korisnika. Nepromjenljiv, izmjena se radi sa "with".
/// Raspoloživo stanje = stanje umanjeno za blokirane iznose (specifikacija, korak 1).
/// </summary>
[DataContract]
public sealed record Account
{
    [DataMember] public string UserId { get; init; } = "";

    // Ukupno novca na računu (uključuje blokirano, jer ono još nije naplaćeno).
    [DataMember] public decimal Balance { get; init; }

    // Zbir blokiranih iznosa po svim aktivnim narudžbama ovog korisnika.
    [DataMember] public decimal BlockedTotal { get; init; }

    // Ne serializuje se (nema DataMember), računa se.
    public decimal Available => Balance - BlockedTotal;
}