using System.Runtime.Serialization;

namespace Models;

/// <summary>
/// Rezultat poziva između servisa. Neuspjeh poslovne prirode (npr. nema drona)
/// vraća se kao rezultat, ne kao izuzetak, jer je to očekivan ishod sage.
/// </summary>
[DataContract]
public sealed record OperationResult
{
    [DataMember] public bool Success { get; init; }
    [DataMember] public ErrorCode Code { get; init; }
    [DataMember] public string? Message { get; init; }

    // Podatak koji operacija vraća (npr. id dodijeljenog drona).
    [DataMember] public string? Value { get; init; }

    public static OperationResult Ok(string? value = null) =>
        new() { Success = true, Code = ErrorCode.None, Value = value };

    public static OperationResult Fail(ErrorCode code, string? message = null) =>
        new() { Success = false, Code = code, Message = message };
}