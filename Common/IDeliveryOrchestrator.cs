using Microsoft.ServiceFabric.Services.Remoting;
using Models;

namespace Common;

/// <summary>Vodi sagu narudžbe i čuva njeno trajno stanje.
/// Particija: World.HashKey(orderId).</summary>
public interface IDeliveryOrchestrator : IService
{
    /// <summary>Prima narudžbu iz Client-a. Upisuje sagu i vraća odmah,
    /// a sama saga se izvršava u pozadini. Value = orderId (iz Idempotency-Key).
    /// Isti zahtjev ponovo daje isti orderId, bez nove narudžbe.</summary>
    Task<OperationResult> SubmitOrderAsync(OrderRequest request);

    /// <summary>Korisnik otkazuje narudžbu (potvrda iz Client-a, mimo modela).
    /// Dozvoljeno samo prije pivota i samo vlasniku (userId se provjerava).</summary>
    Task<OperationResult> CancelOrderAsync(string txId, string userId, Guid orderId);

    /// <summary>Poziva ga DroneService kad istekne vrijeme leta.</summary>
    Task<OperationResult> NotifyDeliveredAsync(string txId, Guid orderId);

    /// <summary>Poziva ga AirspaceService kad zatvaranje sektora pogodi narudžbu.
    /// Isti NoticeId poslat dvaput je bezopasan (outbox ponavlja dok ne dobije Ok).</summary>
    Task<OperationResult> NotifyStormAsync(StormNotice notice);

    // ---- Čitanje (status, asistent, invariant checker) ----
    Task<SagaState?> GetSagaAsync(Guid orderId);
    Task<SagaState[]> GetAllSagasAsync();   // u OVOJ particiji
}