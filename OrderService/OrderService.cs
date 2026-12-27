using System;
using System.Collections.Generic;
using System.Fabric;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Common;
using Microsoft.ServiceFabric.Data;
using Microsoft.ServiceFabric.Data.Collections;
using Microsoft.ServiceFabric.Services.Communication.Runtime;
using Microsoft.ServiceFabric.Services.Remoting.Runtime;
using Microsoft.ServiceFabric.Services.Runtime;
using Models;

namespace OrderService
{
    /// <summary>
    /// Narudžbe i računi korisnika čija se particija dobija iz hash(userId).
    ///
    /// Svaka izmjena iz sage ide kroz RunOnceAsync: provjera txId, izmjena i zapis
    /// o obradi su u ISTOJ transakciji, pa ponovljen poziv ne mijenja ništa.
    ///
    /// Novac po narudžbi:
    ///   blokirano:  Blocked = cijena
    ///   naplaćeno:  Blocked = 0, Charged = cijena
    ///   vraćeno:    Charged = cijena, Refunded = cijena
    ///   oslobođeno: sve 0
    /// </summary>
    internal sealed class OrderService : StatefulService, IOrderService
    {
        private const int MaxAttempts = 3;

        public OrderService(StatefulServiceContext context)
            : base(context)
        { }

        protected override IEnumerable<ServiceReplicaListener> CreateServiceReplicaListeners() =>
            this.CreateServiceRemotingReplicaListeners();

        // ---------- Koraci sage ----------

        public Task<OperationResult> CreateAndBlockAsync(
            string txId, Guid orderId, string userId, int destX, int destY, decimal price) =>
            RunOnceAsync(txId, async tx =>
            {
                var accounts = await AccountsAsync();
                var orders = await OrdersAsync();

                // Update lock: dvije narudžbe istog korisnika ne smiju
                // istovremeno vidjeti isto raspoloživo stanje.
                var account = await accounts.TryGetValueAsync(tx, userId, LockMode.Update);
                if (!account.HasValue)
                    return OperationResult.Fail(ErrorCode.NotFound, "račun ne postoji");

                var existing = await orders.TryGetValueAsync(tx, orderId, LockMode.Update);
                if (existing.HasValue)
                {
                    var o = existing.Value;
                    bool same = o.UserId == userId && o.DestinationX == destX && o.DestinationY == destY;
                    return same && o.State != OrderState.Rejected
                        ? OperationResult.Ok(orderId.ToString())
                        : OperationResult.Fail(ErrorCode.InvalidState, o.Reason ?? "narudžba već postoji");
                }

                var order = new Order
                {
                    OrderId = orderId,
                    UserId = userId,
                    DestinationX = destX,
                    DestinationY = destY,
                    Price = price,
                    CreatedAtUtc = DateTime.UtcNow
                };

                var error = ErrorCode.None;
                var reason = World.ValidateDestination(destX, destY);
                if (reason != null)
                    error = ErrorCode.InvalidDestination;
                else if (price <= 0 || account.Value.Available < price)
                {
                    error = price <= 0 ? ErrorCode.InvalidState : ErrorCode.InsufficientFunds;
                    reason = price <= 0 ? "neispravna cijena" : "nedovoljno sredstava";
                }

                // I odbijena narudžba se čuva, da korisnik vidi razlog.
                if (error != ErrorCode.None)
                {
                    await orders.AddAsync(tx, orderId,
                        order with { State = OrderState.Rejected, Reason = reason });
                    return OperationResult.Fail(error, reason);
                }

                await accounts.SetAsync(tx, userId,
                    account.Value with { BlockedTotal = account.Value.BlockedTotal + price });
                await orders.AddAsync(tx, orderId,
                    order with { State = OrderState.Created, BlockedAmount = price });
                return OperationResult.Ok(orderId.ToString());
            });

        public Task<OperationResult> ChargeAsync(string txId, string userId, Guid orderId) =>
            ChangeOrderAsync(txId, userId, orderId, (order, account) =>
            {
                if (IsClosed(order.State))
                    return Refuse($"naplata nije dozvoljena u stanju {order.State}");
                if (order.ChargedAmount > 0)
                    return Unchanged();   // nikad dvaput
                if (order.BlockedAmount <= 0)
                    return Refuse("nema blokiranog iznosa");

                var amount = order.BlockedAmount;
                return (OperationResult.Ok(),
                    order with { BlockedAmount = 0, ChargedAmount = amount },
                    account with
                    {
                        Balance = account.Balance - amount,
                        BlockedTotal = account.BlockedTotal - amount
                    });
            });

        public Task<OperationResult> ReleaseBlockAsync(
            string txId, string userId, Guid orderId, OrderState finalState, string reason) =>
            ChangeOrderAsync(txId, userId, orderId, (order, account) =>
            {
                if (finalState is not (OrderState.Rejected or OrderState.Cancelled))
                    return Refuse($"neispravno konačno stanje {finalState}");

                // Već zatvorena (npr. RefundAsync je kompenzovao korak 4 prije koraka 1).
                if (IsClosed(order.State) && order.BlockedAmount == 0)
                    return Unchanged();
                if (order.ChargedAmount > 0 || order.State == OrderState.Delivered)
                    return Refuse("iznos je naplaćen, potreban je povrat");

                return (OperationResult.Ok(),
                    order with { State = finalState, Reason = reason, BlockedAmount = 0 },
                    account with { BlockedTotal = account.BlockedTotal - order.BlockedAmount });
            },
            // Korak 1 nije ni izvršen: nema šta da se oslobodi.
            missingIsOk: true);

        public Task<OperationResult> RefundAsync(
            string txId, string userId, Guid orderId, OrderState finalState, string reason) =>
            ChangeOrderAsync(txId, userId, orderId, (order, account) =>
            {
                if (finalState is not (OrderState.Cancelled or OrderState.Refunded))
                    return Refuse($"neispravno konačno stanje {finalState}");
                if (order.RefundedAmount > 0)
                    return Unchanged();   // nikad dvaput
                if (order.State == OrderState.Delivered)
                    return Refuse("narudžba je već isporučena");
                if (order.ChargedAmount <= 0)
                    return Refuse("ništa nije naplaćeno");

                return (OperationResult.Ok(),
                    order with { State = finalState, Reason = reason, RefundedAmount = order.ChargedAmount },
                    account with { Balance = account.Balance + order.ChargedAmount });
            });

        public Task<OperationResult> SetStateAsync(
            string txId, string userId, Guid orderId, OrderState state) =>
            ChangeOrderAsync(txId, userId, orderId, (order, account) =>
            {
                if (order.State == state)
                    return Unchanged();

                // Dozvoljeno samo naprijed, korak po korak.
                bool allowed = (order.State, state) switch
                {
                    (OrderState.Created, OrderState.Processing) => true,
                    (OrderState.Processing, OrderState.InFlight) => order.ChargedAmount > 0,
                    (OrderState.InFlight, OrderState.Delivered) => true,
                    _ => false
                };
                return allowed
                    ? (OperationResult.Ok(), order with { State = state }, null)
                    : Refuse($"prelaz {order.State} -> {state} nije dozvoljen");
            });

        // ---------- Čitanje ----------

        public async Task<Order?> GetOrderAsync(string userId, Guid orderId)
        {
            var orders = await OrdersAsync();
            using var tx = StateManager.CreateTransaction();
            var found = await orders.TryGetValueAsync(tx, orderId);
            // Tuđa narudžba se ponaša kao da ne postoji.
            return found.HasValue && found.Value.UserId == userId ? found.Value : null;
        }

        public async Task<Order[]> GetOrdersAsync(string userId)
        {
            var all = await GetAllOrdersAsync();
            return all.Where(o => o.UserId == userId).OrderByDescending(o => o.CreatedAtUtc).ToArray();
        }

        public async Task<Account?> GetAccountAsync(string userId)
        {
            var accounts = await AccountsAsync();
            using var tx = StateManager.CreateTransaction();
            var found = await accounts.TryGetValueAsync(tx, userId);
            return found.HasValue ? found.Value : null;
        }

        // ---------- Seed i invariant checker ----------

        public async Task<OperationResult> EnsureAccountAsync(string userId, decimal balance)
        {
            if (string.IsNullOrWhiteSpace(userId) || balance < 0)
                return OperationResult.Fail(ErrorCode.InvalidState, "neispravan račun");

            var accounts = await AccountsAsync();
            using var tx = StateManager.CreateTransaction();
            await accounts.TryAddAsync(tx, userId, new Account { UserId = userId, Balance = balance });
            await tx.CommitAsync();
            return OperationResult.Ok();
        }

        public async Task<Order[]> GetAllOrdersAsync() => await ReadAllAsync(await OrdersAsync());

        public async Task<Account[]> GetAllAccountsAsync() => await ReadAllAsync(await AccountsAsync());

        // ---------- Pomoćne metode ----------

        private Task<IReliableDictionary<string, Account>> AccountsAsync() =>
            StateManager.GetOrAddAsync<IReliableDictionary<string, Account>>("accounts");

        private Task<IReliableDictionary<Guid, Order>> OrdersAsync() =>
            StateManager.GetOrAddAsync<IReliableDictionary<Guid, Order>>("orders");

        private Task<IReliableDictionary<string, TxRecord>> TransactionsAsync() =>
            StateManager.GetOrAddAsync<IReliableDictionary<string, TxRecord>>("transactions");

        private static bool IsClosed(OrderState s) =>
            s is OrderState.Rejected or OrderState.Cancelled or OrderState.Refunded;

        // Ishod izmjene: rezultat + nova narudžba i račun (null = ne upisuj).
        private static (OperationResult, Order?, Account?) Unchanged() =>
            (OperationResult.Ok(), null, null);

        private static (OperationResult, Order?, Account?) Refuse(string message) =>
            (OperationResult.Fail(ErrorCode.InvalidState, message), null, null);

        /// <summary>Učita račun i narudžbu (uvijek tim redom, da nema deadlock-a),
        /// primijeni izmjenu i upiše rezultat.</summary>
        private Task<OperationResult> ChangeOrderAsync(
            string txId, string userId, Guid orderId,
            Func<Order, Account, (OperationResult, Order?, Account?)> change,
            bool missingIsOk = false) =>
            RunOnceAsync(txId, async tx =>
            {
                var accounts = await AccountsAsync();
                var orders = await OrdersAsync();

                var account = await accounts.TryGetValueAsync(tx, userId, LockMode.Update);
                var order = await orders.TryGetValueAsync(tx, orderId, LockMode.Update);

                if (!order.HasValue && missingIsOk)
                    return OperationResult.Ok();
                if (!account.HasValue || !order.HasValue || order.Value.UserId != userId)
                    return OperationResult.Fail(ErrorCode.NotFound, "narudžba ne postoji");

                var (result, newOrder, newAccount) = change(order.Value, account.Value);
                if (newAccount != null) await accounts.SetAsync(tx, userId, newAccount);
                if (newOrder != null) await orders.SetAsync(tx, orderId, newOrder);
                return result;
            });

        private async Task<OperationResult> RunOnceAsync(
            string txId, Func<ITransaction, Task<OperationResult>> operation)
        {
            var processed = await TransactionsAsync();

            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var tx = StateManager.CreateTransaction();

                    var done = await processed.TryGetValueAsync(tx, txId, LockMode.Update);
                    if (done.HasValue) return done.Value.Result;

                    var result = await operation(tx);
                    await processed.AddAsync(tx, txId, new TxRecord
                    {
                        TxId = txId,
                        Result = result,
                        CompletedAtUtc = DateTime.UtcNow
                    });
                    await tx.CommitAsync();
                    return result;
                }
                catch (TimeoutException) when (attempt < MaxAttempts)
                {
                    // Čekanje na lock je isteklo; transakcija je poništena, pokušaj ponovo.
                    await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt));
                }
            }
        }

        private async Task<T[]> ReadAllAsync<TKey, T>(IReliableDictionary<TKey, T> dictionary)
            where TKey : IComparable<TKey>, IEquatable<TKey>
        {
            var items = new List<T>();
            using var tx = StateManager.CreateTransaction();
            var enumerator = (await dictionary.CreateEnumerableAsync(tx)).GetAsyncEnumerator();
            while (await enumerator.MoveNextAsync(CancellationToken.None))
                items.Add(enumerator.Current.Value);
            return items.ToArray();
        }
    }
}
