using Microsoft.ServiceFabric.Services.Remoting;
using Models;

namespace Common;

/// <summary>Rezervacije (sektor, slot) i zatvaranje sektora.
/// Particija: World.HashKey(sectorId). Jedan sektor je uvijek u jednoj particiji.</summary>
public interface IAirspaceService : IService
{
    /// <summary>Korak 3, jedan par. Fail(SlotTaken) ili Fail(SectorClosed).
    /// Isti txId ili isti par za istu narudžbu ponovo daje Ok (idempotentno).</summary>
    Task<OperationResult> ReserveAsync(string txId, SlotReservation reservation);

    /// <summary>Oslobađa par, ali samo ako ga drži ta narudžba. Ako ga nema, Ok.</summary>
    Task<OperationResult> ReleaseAsync(string txId, SlotReservation reservation);

    /// <summary>Da li je sektor zatvoren u datom slotu (orkestrator pita prije polijetanja).</summary>
    Task<bool> IsClosedAsync(int x, int y, long slot);

    /// <summary>Oluja: zatvara sektor od tekućeg slota + 1, na durationSlots slotova.
    /// U istoj transakciji upisuje StormNotice za svaku pogođenu narudžbu (outbox).
    /// Value = broj pogođenih narudžbi.</summary>
    Task<OperationResult> CloseSectorAsync(int x, int y, int durationSlots);

    // ---- Za invariant checker i asistenta ("sektor je zatvoren zbog oluje") ----
    Task<SlotReservation[]> GetReservationsAsync();   // u OVOJ particiji
    Task<SectorClosure[]> GetClosuresAsync();         // u OVOJ particiji
}