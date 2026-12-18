using System.Text.Json;
using HelpApp.Data;
using Microsoft.EntityFrameworkCore;

namespace HelpApp.Services;

/// <summary>Раз в минуту: таймауты заявок, неоплаченные счета, награды закончившегося сезона.</summary>
public class Background(IServiceScopeFactory scopes, ILogger<Background> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));

        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<HelpService>();
                var game = scope.ServiceProvider.GetRequiredService<Gamification>();

                await WriteGate.Lock.WaitAsync(ct);
                try
                {
                    await svc.TickAsync(ct);
                    await game.AwardFinishedSeasonsAsync();
                }
                finally
                {
                    WriteGate.Lock.Release();
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Background tick failed");
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }
}

/// <summary>Одноразовый перенос старых users.json / requests.json в SQLite (если БД пустая).</summary>
public static class LegacyImport
{
    class OldUser
    {
        public string Name { get; set; } = "";
        public string Salt { get; set; } = "";
        public string Hash { get; set; } = "";
        public int Reputation { get; set; }
        public DateTime Created { get; set; }
        public string Bio { get; set; } = "";
        public string City { get; set; } = "";
        public bool Verified { get; set; }
    }

    class OldRequest
    {
        public string Owner { get; set; } = "";
        public string Name { get; set; } = "";
        public string Phone { get; set; } = "";
        public string Address { get; set; } = "";
        public string Need { get; set; } = "";
        public DateTime Date { get; set; }
        public string Status { get; set; } = "open";
        public string Volunteer { get; set; } = "";
        public DateTime? TakenAt { get; set; }
        public DateTime? ClaimedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public int RepGained { get; set; }
        public string DisputeReason { get; set; } = "";
        public bool HomeVisit { get; set; }
        public int Rating { get; set; }
        public string Review { get; set; } = "";
    }

    public static void Run(AppDb db, string usersFile, string requestsFile, ILogger log)
    {
        if (db.Users.Any() || !File.Exists(usersFile)) return;

        var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var oldUsers = JsonSerializer.Deserialize<List<OldUser>>(File.ReadAllText(usersFile), opt) ?? new();

        foreach (var o in oldUsers.Where(o => o.Name != ""))
        {
            db.Users.Add(new User
            {
                Name = o.Name, Salt = o.Salt, Hash = o.Hash, Reputation = o.Reputation,
                Created = o.Created == default ? DateTime.UtcNow : o.Created, Bio = o.Bio, City = o.City, Verified = o.Verified
            });
        }

        db.SaveChanges();
        var ids = db.Users.ToDictionary(u => u.Name, u => u.Id, StringComparer.OrdinalIgnoreCase);

        if (File.Exists(requestsFile))
        {
            var oldReqs = JsonSerializer.Deserialize<List<OldRequest>>(File.ReadAllText(requestsFile), opt) ?? new();

            foreach (var o in oldReqs.Where(o => o.Owner != ""))
            {
                db.Requests.Add(new HelpRequest
                {
                    OwnerId = ids.TryGetValue(o.Owner, out int oid) ? oid : null,
                    VolunteerId = ids.TryGetValue(o.Volunteer, out int vid) ? vid : null,
                    Name = o.Name, Phone = o.Phone, Address = o.Address, Need = o.Need, Date = o.Date, Status = o.Status,
                    TakenAt = o.TakenAt, ClaimedAt = o.ClaimedAt, CompletedAt = o.CompletedAt, RepGained = o.RepGained,
                    DisputeReason = o.DisputeReason, HomeVisit = o.HomeVisit, Rating = o.Rating, Review = o.Review
                });
            }

            db.SaveChanges();
        }

        log.LogInformation("Импортировано из JSON: {Users} пользователей", oldUsers.Count);
    }
}
