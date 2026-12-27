using Common;
using Models;

namespace Client
{
    internal static class SeedEndpoints
    {
        // user0 ima 1 € (test nedovoljnih sredstava), user1..user10 po 100 €.
        private static readonly string[] Users =
            Enumerable.Range(0, 11).Select(i => $"user{i}").ToArray();

        public static void MapSeed(this WebApplication app)
        {
            // Ponovljivo: postojeći računi i dronovi se ne mijenjaju.
            app.MapPost("/api/seed", async () =>
            {
                foreach (var user in Users)
                {
                    var result = await Proxies.Order(user)
                        .EnsureAccountAsync(user, user == "user0" ? 1m : 100m);
                    if (!result.Success) return Results.Problem($"{user}: {result.Message}");
                }

                for (int zone = 0; zone < World.ZoneCount; zone++)
                {
                    var result = await Proxies.Drone(zone).EnsureDronesAsync(zone);
                    if (!result.Success) return Results.Problem($"zona {zone}: {result.Message}");
                }

                return Results.Ok();
            });

            app.MapGet("/api/stanje", async () =>
            {
                var accounts = new List<Account>();
                foreach (var user in Users)
                {
                    var account = await Proxies.Order(user).GetAccountAsync(user);
                    if (account != null) accounts.Add(account);
                }

                var drones = new List<Drone>();
                for (int zone = 0; zone < World.ZoneCount; zone++)
                    drones.AddRange(await Proxies.Drone(zone).GetDronesAsync());

                return Results.Ok(new { accounts, drones });
            });
        }
    }
}
