using System.Runtime.Serialization;

namespace Models;

/// <summary>
/// Zapis obrađene operacije. Servis ga upiše u istoj transakciji u kojoj
/// izvrši operaciju. Ako isti txId stigne ponovo (ponovljen poziv, failover,
/// dupli klik), servis vrati upisani rezultat i ne radi ništa drugo.
/// </summary>
[DataContract]
public sealed record TxRecord
{
    [DataMember] public string TxId { get; init; } = "";
    [DataMember] public OperationResult Result { get; init; } = OperationResult.Ok();
    [DataMember] public DateTime CompletedAtUtc { get; init; }
}