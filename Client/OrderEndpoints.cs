using Common;
using Models;

namespace Client
{
    internal static class OrderEndpoints
    {
        public static void MapOrders(this WebApplication app)
        {
            app.MapGet("/", () => Results.Content(Page, "text/html; charset=utf-8"));

            app.MapPost("/api/orders", async (NewOrder body, HttpRequest http) =>
            {
                var key = http.Headers["Idempotency-Key"].ToString();
                if (!IsUser(body.UserId)) return Results.BadRequest("nepoznat korisnik");
                if (key.Length is 0 or > 100) return Results.BadRequest("nedostaje Idempotency-Key");
                var error = World.ValidateDestination(body.X, body.Y);
                if (error != null) return Results.BadRequest(error);

                var request = new OrderRequest
                {
                    UserId = body.UserId,
                    DestinationX = body.X,
                    DestinationY = body.Y,
                    IdempotencyKey = key,
                    // Zaglavlje za testove; orkestrator ga prima samo u testnom režimu.
                    FailStep = int.TryParse(http.Headers["X-Fail-Step"], out var step) && step is >= 1 and <= 4
                        ? step : 0
                };
                var result = await Proxies.Orchestrator(request.DeriveOrderId()).SubmitOrderAsync(request);
                return result.Success
                    ? Results.Ok(new { orderId = result.Value })
                    : Results.Conflict(result.Message);
            });

            // Saga i slotovi koje narudžba još drži (za test skripte).
            app.MapGet("/api/sagas/{orderId:guid}", async (Guid orderId) =>
            {
                var saga = await Proxies.Orchestrator(orderId).GetSagaAsync(orderId);
                if (saga == null) return Results.NotFound();

                var slots = new List<SlotReservation>();
                foreach (var s in World.Route(saga.DestinationX, saga.DestinationY))
                    slots.AddRange((await Proxies.Airspace(s.X, s.Y).GetReservationsAsync())
                        .Where(r => r.OrderId == orderId && r.SectorX == s.X && r.SectorY == s.Y));

                return Results.Ok(new { saga, slots });
            });

            app.MapGet("/api/orders", async (string user) =>
            {
                if (!IsUser(user)) return Results.BadRequest("nepoznat korisnik");
                var orders = Proxies.Order(user);
                return Results.Ok(new
                {
                    account = await orders.GetAccountAsync(user),
                    orders = await orders.GetOrdersAsync(user)
                });
            });
        }

        private static bool IsUser(string? user) =>
            Enumerable.Range(0, 11).Any(i => user == $"user{i}");

        private sealed record NewOrder(string UserId, int X, int Y);

        private const string Page = """
            <!doctype html><meta charset="utf-8"><title>Dostava dronovima</title>
            <style>body{font-family:sans-serif;max-width:40em;margin:2em auto}td,th{padding:2px 10px;text-align:left}input{width:4em}</style>
            <h1>Dostava dronovima</h1>
            <p>Korisnik <select id="user"></select>
            x <input id="x" type="number" min="0" max="9" value="3">
            y <input id="y" type="number" min="0" max="9" value="2">
            <button id="send">Naruči</button> <button id="fresh">Nova narudžba</button></p>
            <p id="msg"></p><p id="money"></p>
            <table><thead><tr><th>Narudžba</th><th>Odredište</th><th>Cijena</th><th>Stanje</th><th>Razlog</th></tr></thead><tbody id="rows"></tbody></table>
            <script>
            const $ = id => document.getElementById(id);
            for (let i = 0; i <= 10; i++) $('user').add(new Option('user' + i));
            $('user').value = 'user1';
            // Isti ključ dok se forma ne promijeni: dupli klik ne pravi novu narudžbu.
            let key;
            const newKey = () => { key = Date.now() + '-' + Math.random().toString(36).slice(2); $('msg').textContent = ''; };
            newKey();
            $('x').onchange = $('y').onchange = newKey;
            $('user').onchange = () => { newKey(); load(); };
            $('fresh').onclick = newKey;
            $('send').onclick = async () => {
              const r = await fetch('/api/orders', { method: 'POST',
                headers: { 'Content-Type': 'application/json', 'Idempotency-Key': key },
                body: JSON.stringify({ userId: $('user').value, x: +$('x').value, y: +$('y').value }) });
              const data = await r.json().catch(() => r.statusText);
              $('msg').textContent = r.ok ? 'Primljeno: ' + data.orderId.slice(0, 8) : 'Greška: ' + data;
              load();
            };
            async function load() {
              const r = await fetch('/api/orders?user=' + $('user').value);
              if (!r.ok) return;
              const data = await r.json();
              const a = data.account;
              $('money').textContent = a ? `Stanje ${a.balance} €, blokirano ${a.blockedTotal} €` : 'Nema računa (pokreni seed.ps1)';
              $('rows').replaceChildren(...data.orders.map(o => {
                const tr = document.createElement('tr');
                for (const v of [o.orderId.slice(0, 8), `(${o.destinationX},${o.destinationY})`, o.price + ' €', o.state, o.reason ?? ''])
                  tr.insertCell().textContent = v;
                return tr;
              }));
            }
            load(); setInterval(load, 2000);
            </script>
            """;
    }
}
