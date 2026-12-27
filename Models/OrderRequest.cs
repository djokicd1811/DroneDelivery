using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace Models;

/// <summary>Šta Client šalje kad korisnik napravi narudžbu.</summary>
[DataContract]
public sealed record OrderRequest
{
    [DataMember] public string UserId { get; init; } = "";
    [DataMember] public int DestinationX { get; init; }
    [DataMember] public int DestinationY { get; init; }

    // Zaglavlje Idempotency-Key iz HTTP zahtjeva.
    [DataMember] public string IdempotencyKey { get; init; } = "";

    // Samo za testni režim (O2): korak 1..4 koji treba da otkaže, 0 = nijedan.
    [DataMember] public int FailStep { get; init; }

    /// <summary>
    /// Id narudžbe se izvodi iz (userId, Idempotency-Key). Isti ključ daje isti id,
    /// pa 100 istih zahtjeva ciljaju jednu narudžbu (O3), a servisi je prepoznaju
    /// po tom id-u. Nije Guid.NewGuid(), jer bi svaki klik napravio novu narudžbu.
    /// </summary>
    public Guid DeriveOrderId()
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{UserId}|{IdempotencyKey}"));
        return new Guid(hash.AsSpan(0, 16));
    }
}