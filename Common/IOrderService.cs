using Microsoft.ServiceFabric.Services.Remoting;
using Models;

namespace Common;

/// <summary>Narudžbe i račun korisnika. Particija: World.HashKey(userId).</summary>
public interface IOrderService : IService
{
    // ---- Koraci sage ----

    /// <summary>Korak 1: kreira narudžbu (stanje Created) i blokira iznos.
    /// Fail(InsufficientFunds) ako raspoloživo stanje nije dovoljno.</summary>
    Task<OperationResult> CreateAndBlockAsync(
        string txId, Guid orderId, string userId, int destX, int destY, decimal price);

    /// <summary>Korak 4: naplaćuje blokirani iznos (nikad dvaput).</summary>
    Task<OperationResult> ChargeAsync(string txId, string userId, Guid orderId);

    /// <summary>Kompenzacija koraka 1: oslobađa blokirani iznos i postavlja
    /// konačno stanje (Rejected ili Cancelled) sa razlogom.</summary>
    Task<OperationResult> ReleaseBlockAsync(
        string txId, string userId, Guid orderId, OrderState finalState, string reason);

    /// <summary>Vraća naplaćeni novac kao novu poslovnu operaciju (svoj txId).
    /// Kompenzacija koraka 4 (finalState = Cancelled) i povrat poslije oluje
    /// poslije pivota (finalState = Refunded).</summary>
    Task<OperationResult> RefundAsync(
        string txId, string userId, Guid orderId, OrderState finalState, string reason);

    /// <summary>Običan prelaz stanja: Processing, InFlight, Delivered.</summary>
    Task<OperationResult> SetStateAsync(
        string txId, string userId, Guid orderId, OrderState state);

    // ---- Čitanje ----
    Task<Order?> GetOrderAsync(string userId, Guid orderId);
    Task<Order[]> GetOrdersAsync(string userId);
    Task<Account?> GetAccountAsync(string userId);

    // ---- Seed i invariant checker ----

    /// <summary>Kreira račun ako ne postoji (ponovljiv seed). Postojeći ne mijenja.</summary>
    Task<OperationResult> EnsureAccountAsync(string userId, decimal balance);

    /// <summary>Sve narudžbe i računi u OVOJ particiji (checker obilazi sve 4).</summary>
    Task<Order[]> GetAllOrdersAsync();
    Task<Account[]> GetAllAccountsAsync();
}