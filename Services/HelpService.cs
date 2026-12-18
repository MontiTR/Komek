using HelpApp.Data;
using Microsoft.EntityFrameworkCore;

namespace HelpApp.Services;

public record NewRequest(string? Name, string? Phone, string? Address, string? City, string? Category, string? Need, bool HomeVisit, string? Kind, int Price);

public record RequestView(
    int Id, string Owner, string Name, string Phone, string Address, string City, string Category, string Need, DateTime Date,
    string Status, string Volunteer, int VolunteerRep, int RepGained, bool CanSeeContacts, string DisputeReason,
    DateTime? TakenAt, DateTime? ClaimedAt, bool HomeVisit, int Rating, string Review,
    string Kind, int Price, string Escrow, bool Boosted, DateTime? BoostedUntil, string OwnerRank, string OwnerRankIcon, bool OwnerVerified,
    bool Mine, bool IsVolunteer);

/// <summary>Сериализует записи: SQLite — один писатель, а бизнес-правила (взять заявку и т.п.) требуют атомарности.</summary>
public static class WriteGate
{
    public static readonly SemaphoreSlim Lock = new(1, 1);
}

public class HelpService(AppDb db, Gamification game, PaymentService pay)
{
    const string Gone = "Удалённый пользователь";

    static string Cut(string? text, int max)
    {
        string s = (text ?? "").Trim();
        return s.Length > max ? s[..max] : s;
    }

    static readonly string[] ActiveStates = { "awaiting_payment", "open", "taken", "claimed", "disputed" };
    static readonly string[] WorkStates = { "taken", "claimed", "disputed" };

    static bool Active(string s) => ActiveStates.Contains(s);

    public async Task<List<RequestView>> FeedAsync(int? viewer, bool admin, string filter, string? kind, string? city, string? category)
    {
        var q = db.Requests.AsNoTracking().Include(r => r.Owner).Include(r => r.Volunteer).Include(r => r.Reports).AsQueryable();

        q = filter switch
        {
            "mine" when viewer != null => q.Where(r => r.OwnerId == viewer || r.VolunteerId == viewer),
            "done" => q.Where(r => r.Status == "done"),
            "all" => q.Where(r => r.Status != "awaiting_payment" || r.OwnerId == viewer),
            _ => q.Where(r => r.Status == "open")
        };

        if (kind is "free" or "paid") q = q.Where(r => r.Kind == kind);
        if (!string.IsNullOrWhiteSpace(city)) q = q.Where(r => r.City == city.Trim());
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(r => r.Category == category);

        var list = await q.OrderByDescending(r => r.Date).Take(300).ToListAsync();
        DateTime now = DateTime.UtcNow;

        return list
            .Where(r => admin || r.Reports.Count < Rules.HideAfterReports || r.OwnerId == viewer || r.VolunteerId == viewer)
            // Продвинутые — сверху; дальше «свежесть» с бонусом по рангу автора (+6 ч за уровень приоритета).
            .OrderByDescending(r => r.BoostedUntil > now)
            .ThenByDescending(r => r.Date.AddHours(6 * Rules.RankOf(r.Owner?.Reputation ?? 0).FeedPriority))
            .Select(r => View(r, viewer, admin))
            .ToList();
    }

    public async Task<RequestView?> GetAsync(int id, int? viewer, bool admin)
    {
        var r = await db.Requests.AsNoTracking().Include(x => x.Owner).Include(x => x.Volunteer).FirstOrDefaultAsync(x => x.Id == id);
        return r == null ? null : View(r, viewer, admin);
    }

    static RequestView View(HelpRequest r, int? viewer, bool admin)
    {
        bool see = admin || (viewer != null && (r.OwnerId == viewer || r.VolunteerId == viewer));
        var rank = Rules.RankOf(r.Owner?.Reputation ?? 0);
        bool boosted = r.BoostedUntil > DateTime.UtcNow;

        return new RequestView(
            r.Id, r.Owner?.Name ?? Gone, r.Name, see ? r.Phone : "", see ? r.Address : "", r.City, r.Category, r.Need, r.Date,
            r.Status, r.Volunteer?.Name ?? (r.VolunteerId == null && r.Status == "done" ? Gone : ""), r.Volunteer?.Reputation ?? 0,
            r.RepGained, see, see ? r.DisputeReason : "", r.TakenAt, r.ClaimedAt, r.HomeVisit, r.Rating, r.Review,
            r.Kind, r.Price, see ? r.Escrow : "", boosted, boosted ? r.BoostedUntil : null,
            rank.Title, rank.Icon, r.Owner?.Verified ?? false,
            viewer != null && r.OwnerId == viewer, viewer != null && r.VolunteerId == viewer);
    }

    public async Task<(string? error, int id, string? payUrl)> AddAsync(User owner, NewRequest d, CancellationToken ct)
    {
        string name = Cut(d.Name, 50), need = Cut(d.Need, 1000);
        string kind = d.Kind == "paid" ? "paid" : "free";
        string category = Rules.Categories.Contains(d.Category) ? d.Category! : "other";

        if (name == "" || need.Length < 10) return ("Заполните имя и описание (минимум 10 символов)", 0, null);
        if (kind == "paid" && (d.Price < Rules.MinPrice || d.Price > Rules.MaxPrice))
            return ($"Цена: от {Rules.MinPrice} до {Rules.MaxPrice} тг", 0, null);

        var rank = Rules.RankOf(owner.Reputation);
        int active = await db.Requests.CountAsync(x => x.OwnerId == owner.Id && ActiveStates.Contains(x.Status), ct);

        if (active >= rank.MaxRequests)
            return ($"На ранге «{rank.Title}» можно иметь до {rank.MaxRequests} активных заявок", 0, null);

        var r = new HelpRequest
        {
            OwnerId = owner.Id,
            Name = name,
            Phone = Cut(d.Phone, 30),
            Address = Cut(d.Address, 120),
            City = Cut(d.City, 40) is { Length: > 0 } c ? c : owner.City,
            Category = category,
            Need = need,
            HomeVisit = d.HomeVisit,
            Kind = kind,
            Price = kind == "paid" ? d.Price : 0,
            Status = kind == "paid" ? "awaiting_payment" : "open",
            Escrow = kind == "paid" ? "pending" : "none"
        };

        db.Requests.Add(r);
        await db.SaveChangesAsync(ct);

        string? payUrl = null;

        if (kind == "paid")
        {
            (_, payUrl) = await pay.CreateAsync(owner.Id, "escrow", r.Id, "", r.Price, 0, $"Оплата заявки #{r.Id}", ct);
        }

        return (null, r.Id, payUrl);
    }

    public async Task<string?> TakeAsync(int id, User u)
    {
        var r = await db.Requests.FindAsync(id);
        if (r == null) return "Заявка не найдена";
        if (r.Status != "open") return "Заявка уже занята или закрыта";
        if (r.OwnerId == u.Id) return "Нельзя взять свою заявку";

        var rank = Rules.RankOf(u.Reputation);
        int mine = await db.Requests.CountAsync(x => x.VolunteerId == u.Id && WorkStates.Contains(x.Status));

        if (mine >= rank.MaxTasks)
            return $"На ранге «{rank.Title}» можно вести заявок: {rank.MaxTasks}. Завершите текущие или повысьте репутацию";
        if (r.Kind == "paid" && !rank.CanPaid)
            return "Платные заявки доступны с ранга «Помощник» (5 репутации)";
        if (r.HomeVisit && (!u.Verified || !rank.CanHomeVisit))
            return "Визит домой: нужен подтверждённый профиль ✓ и ранг «Помощник» или выше";

        r.Status = "taken";
        r.VolunteerId = u.Id;
        r.TakenAt = DateTime.UtcNow;
        db.Messages.Add(new Message { Chat = $"r:{r.Id}", Text = $"🤝 {u.Name} взял(а) заявку. Договоритесь о деталях здесь." });
        return null;
    }

    public async Task<string?> ReleaseAsync(int id, User u)
    {
        var r = await db.Requests.FindAsync(id);
        if (r == null || r.Status != "taken" || r.VolunteerId != u.Id) return "Нельзя отказаться от этой заявки";

        u.Reputation -= Rules.ReleasePenalty;
        r.Status = "open";
        r.VolunteerId = null;
        r.TakenAt = null;
        return null;
    }

    public async Task<string?> ClaimAsync(int id, User u)
    {
        var r = await db.Requests.FindAsync(id);
        if (r == null || r.Status != "taken" || r.VolunteerId != u.Id) return "Эту заявку нельзя отметить выполненной";

        r.Status = "claimed";
        r.ClaimedAt = DateTime.UtcNow;
        return null;
    }

    public async Task<string?> ConfirmAsync(int id, User u)
    {
        var r = await db.Requests.FindAsync(id);
        if (r == null || r.Status != "claimed" || r.OwnerId != u.Id) return "Эту заявку нельзя подтвердить";

        await CompleteAsync(r);
        return null;
    }

    public async Task<string?> DisputeAsync(int id, User u, string? reason)
    {
        string text = Cut(reason, 300);
        if (text.Length < 5) return "Опишите причину спора (минимум 5 символов)";

        var r = await db.Requests.FindAsync(id);
        if (r == null || r.Status != "claimed" || r.OwnerId != u.Id) return "Эту заявку нельзя оспорить";

        r.Status = "disputed";
        r.DisputeReason = text;
        return null;
    }

    public async Task<string?> CancelAsync(int id, User u, CancellationToken ct)
    {
        var r = await db.Requests.FindAsync(id);
        if (r == null || (r.Status != "open" && r.Status != "awaiting_payment") || r.OwnerId != u.Id) return "Эту заявку нельзя отменить";

        if (r.Status == "awaiting_payment")
        {
            foreach (var p in await db.Payments.Where(p => p.RequestId == r.Id && p.Status == "pending").ToListAsync(ct))
                await pay.CancelAsync(p, ct);
        }

        await pay.RefundEscrowAsync(r, ct);
        r.Status = "cancelled";
        return null;
    }

    public async Task<string?> ResolveAsync(int id, string winner, CancellationToken ct)
    {
        var r = await db.Requests.FindAsync(id);
        if (r == null) return "Заявка не найдена";
        if (!Active(r.Status)) return "Заявка уже закрыта";

        bool wasDispute = r.Status == "disputed";

        if (winner == "volunteer")
        {
            if (r.VolunteerId == null) return "У заявки нет исполнителя";
            if (wasDispute) await AddRepAsync(r.OwnerId, -Rules.LostDisputePenalty);
            await CompleteAsync(r);
        }
        else if (winner == "owner")
        {
            if (wasDispute) await AddRepAsync(r.VolunteerId, -Rules.LostDisputePenalty);
            await pay.RefundEscrowAsync(r, ct);
            r.Status = "cancelled";
        }
        else return "Неизвестное решение";

        return null;
    }

    public async Task<string?> RateAsync(int id, User u, int stars, string? text)
    {
        if (stars is < 1 or > 5) return "Оценка должна быть от 1 до 5";

        var r = await db.Requests.FindAsync(id);
        if (r == null || r.Status != "done" || r.OwnerId != u.Id || r.VolunteerId == null) return "Оценить можно только свою выполненную заявку";
        if (r.Rating > 0) return "Вы уже оценили эту заявку";

        r.Rating = stars;
        r.Review = Cut(text, 200);

        if (stars == 5 && r.RepGained > 0)
        {
            game.AddPoints(r.VolunteerId.Value, 3, "Оценка 5★");
            await game.GiveBadgeAsync(r.VolunteerId.Value, "five_star");
        }

        return null;
    }

    public async Task<string?> ReportAsync(int id, User u)
    {
        var r = await db.Requests.FindAsync(id);
        if (r == null) return "Заявка не найдена";
        if (r.OwnerId == u.Id) return "Нельзя пожаловаться на свою заявку";
        if (await db.Reports.AnyAsync(x => x.RequestId == id && x.UserId == u.Id)) return "Вы уже отправляли жалобу";

        db.Reports.Add(new Report { RequestId = id, UserId = u.Id });
        return null;
    }

    public async Task<(string? error, string? payUrl)> BoostAsync(int id, User u, string plan, bool useBonus, CancellationToken ct)
    {
        var r = await db.Requests.FindAsync(id);
        if (r == null || r.OwnerId != u.Id) return ("Продвигать можно только свои заявки", null);
        if (r.Status != "open") return ("Продвинуть можно только открытую заявку", null);

        var p = Rules.BoostPlans.FirstOrDefault(x => x.Code == plan);
        if (p == null) return ("Неизвестный тариф", null);

        int price = PriceFor(p, u);
        int bonus = useBonus ? Math.Min(u.Bonus, price) : 0;
        var (_, url) = await pay.CreateAsync(u.Id, "boost", r.Id, p.Code, price - bonus, bonus, $"{p.Title}: заявка #{r.Id}", ct);
        return (null, url);
    }

    public static int PriceFor(BoostPlan p, User u) =>
        (int)Math.Round(p.Price * (100 - Rules.RankOf(u.Reputation).BoostDiscount) / 100.0 / 10.0) * 10;

    async Task AddRepAsync(int? userId, int delta)
    {
        if (userId == null) return;
        var u = await db.Users.FindAsync(userId.Value);
        if (u != null) u.Reputation += delta;
    }

    async Task CompleteAsync(HelpRequest r)
    {
        var vol = r.VolunteerId == null ? null : await db.Users.FindAsync(r.VolunteerId.Value);
        int gain = 0;

        if (vol != null)
        {
            gain = await RepGainAsync(r);
            vol.Reputation += gain;
            game.AddPoints(vol.Id, Rules.PointsForDone(r.Kind == "paid", gain > 0), $"Заявка #{r.Id}");
            pay.ReleaseEscrow(r, vol);

            int count = await db.Requests.CountAsync(x => x.VolunteerId == vol.Id && x.Status == "done") + 1;
            await game.GiveBadgeAsync(vol.Id, "first_help");
            if (count >= 10) await game.GiveBadgeAsync(vol.Id, "help_10");
            if (count >= 50) await game.GiveBadgeAsync(vol.Id, "help_50");
        }

        r.RepGained = gain;
        r.Status = "done";
        r.CompletedAt = DateTime.UtcNow;
    }

    /// <summary>Анти-накрутка: одна пара «заказчик-исполнитель» даёт репутацию раз в 30 дней, не больше 7 в неделю.</summary>
    async Task<int> RepGainAsync(HelpRequest r)
    {
        DateTime now = DateTime.UtcNow;

        bool samePair = await db.Requests.AnyAsync(x =>
            x.Id != r.Id && x.Status == "done" && x.OwnerId == r.OwnerId && x.VolunteerId == r.VolunteerId &&
            x.RepGained > 0 && x.CompletedAt > now.AddDays(-Rules.PairDays));

        if (samePair || r.OwnerId == null) return 0;

        int week = await db.Requests
            .Where(x => x.Status == "done" && x.VolunteerId == r.VolunteerId && x.CompletedAt > now.AddDays(-7))
            .SumAsync(x => x.RepGained);

        return Math.Max(0, Math.Min(1, Rules.WeekRepCap - week));
    }

    /// <summary>Фоновые правила: брошенные заявки возвращаются в ленту, неподтверждённые — закрываются, неоплаченные — удаляются.</summary>
    public async Task TickAsync(CancellationToken ct)
    {
        DateTime now = DateTime.UtcNow;
        DateTime takeLimit = now.AddHours(-Rules.TakeHours), confirmLimit = now.AddHours(-Rules.ConfirmHours), payLimit = now.AddHours(-24);

        foreach (var r in await db.Requests.Where(r => r.Status == "taken" && r.TakenAt < takeLimit).ToListAsync(ct))
        {
            await AddRepAsync(r.VolunteerId, -Rules.AbandonPenalty);
            r.Status = "open";
            r.VolunteerId = null;
            r.TakenAt = null;
        }

        foreach (var r in await db.Requests.Where(r => r.Status == "claimed" && r.ClaimedAt < confirmLimit).ToListAsync(ct))
            await CompleteAsync(r);

        foreach (var r in await db.Requests.Where(r => r.Status == "awaiting_payment" && r.Date < payLimit).ToListAsync(ct))
        {
            r.Status = "cancelled";
            r.Escrow = "none";
        }

        foreach (var p in await db.Payments.Where(p => p.Status == "pending" && p.Created < payLimit).ToListAsync(ct))
            await pay.CancelAsync(p, ct);

        await db.SaveChangesAsync(ct);
    }

    public async Task<string?> DeleteAccountAsync(User u, CancellationToken ct)
    {
        if (await db.Requests.AnyAsync(x => (x.OwnerId == u.Id || x.VolunteerId == u.Id) && ActiveStates.Contains(x.Status) && x.Status != "awaiting_payment", ct))
            return "Сначала завершите или отмените активные заявки и задачи";
        if (u.Balance > 0)
            return $"На балансе {u.Balance} тг — сначала выведите средства";

        foreach (var r in await db.Requests.Where(x => x.OwnerId == u.Id).ToListAsync(ct))
        {
            if (r.Status == "awaiting_payment") r.Status = "cancelled";
            r.Name = Gone;
            r.Phone = "";
            r.Address = "";
            r.Need = "[удалено по запросу пользователя]";
            r.Review = "";
        }

        // Личные сообщения удаляем полностью; в чатах заявок — тоже (они содержат договорённости и контакты).
        await db.Messages.Where(m => m.SenderId == u.Id).ExecuteDeleteAsync(ct);
        await db.Sessions.Where(s => s.UserId == u.Id).ExecuteDeleteAsync(ct);
        db.Users.Remove(u);
        return null;
    }
}
