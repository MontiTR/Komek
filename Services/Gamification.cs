using HelpApp.Data;
using Microsoft.EntityFrameworkCore;

namespace HelpApp.Services;

public record LeaderRow(int Place, string Name, int Points, string Rank, string RankIcon, bool Verified, string City);
public record QuestView(string Id, string Title, string Desc, string Period, int Progress, int Goal, int Reward, bool Claimed = false);
public record CheckInResult(int Streak, int Points, int Bonus, bool Already, string? Gift);

public class Gamification(AppDb db)
{
    public void AddPoints(int userId, int points, string reason)
    {
        if (points != 0)
        {
            db.Points.Add(new PointEvent { UserId = userId, Points = points, Reason = reason });
        }
    }

    public async Task GiveBadgeAsync(int userId, string code)
    {
        bool has = await db.Badges.AnyAsync(b => b.UserId == userId && b.Code == code)
                   || db.Badges.Local.Any(b => b.UserId == userId && b.Code == code);

        if (!has)
        {
            db.Badges.Add(new Badge { UserId = userId, Code = code });
        }
    }

    /// <summary>Ежедневный вход: серия, очки сезона, бонусы за вехи, ежемесячный подарок высоким рангам.</summary>
    public async Task<CheckInResult> CheckInAsync(User u)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5)); // день по времени Казахстана (UTC+5)

        if (u.LastCheckIn == today)
        {
            return new CheckInResult(u.Streak, 0, 0, true, null);
        }

        u.Streak = u.LastCheckIn == today.AddDays(-1) ? u.Streak + 1 : 1;
        u.BestStreak = Math.Max(u.BestStreak, u.Streak);
        u.LastCheckIn = today;

        int points = Rules.StreakPoints(u.Streak);
        int bonus = Rules.StreakBonus(u.Streak);
        AddPoints(u.Id, points, $"Серия {u.Streak} дн.");

        if (u.Streak >= 7) await GiveBadgeAsync(u.Id, "streak_7");
        if (u.Streak >= 30) await GiveBadgeAsync(u.Id, "streak_30");

        string? gift = null;
        var rank = Rules.RankOf(u.Reputation);
        string month = Rules.Season(DateTime.UtcNow);

        if (rank.MonthlyBonus > 0 && u.LastMonthlyGift != month)
        {
            u.LastMonthlyGift = month;
            bonus += rank.MonthlyBonus;
            gift = $"Подарок ранга «{rank.Title}»: +{rank.MonthlyBonus} бонусов";
        }

        if (bonus > 0)
        {
            u.Bonus += bonus;
            db.WalletTxs.Add(new WalletTx { UserId = u.Id, Amount = bonus, Kind = "bonus", Currency = "BONUS", Note = $"Серия {u.Streak} дн." });
        }

        return new CheckInResult(u.Streak, points, bonus, false, gift);
    }

    /// <summary>period: week | season | all. city: фильтр по городу (пусто — все).</summary>
    public async Task<List<LeaderRow>> LeaderboardAsync(string period, string? city, int take = 50)
    {
        DateTime now = DateTime.UtcNow;
        DateTime? from = period switch
        {
            "week" => now.AddDays(-7),
            "season" => new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc),
            _ => null
        };

        var q = db.Points.AsQueryable();

        if (from != null)
        {
            q = q.Where(p => p.Created >= from);
        }

        var sums = await q.GroupBy(p => p.UserId)
            .Select(g => new { UserId = g.Key, Points = g.Sum(x => x.Points) })
            .Where(x => x.Points > 0)
            .OrderByDescending(x => x.Points)
            .Take(500)
            .ToListAsync();

        var ids = sums.Select(s => s.UserId).ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);

        return sums
            .Where(s => users.ContainsKey(s.UserId))
            .Where(s => string.IsNullOrWhiteSpace(city) || string.Equals(users[s.UserId].City, city.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(take)
            .Select((s, i) =>
            {
                var u = users[s.UserId];
                var r = Rules.RankOf(u.Reputation);
                return new LeaderRow(i + 1, u.Name, s.Points, r.Title, r.Icon, u.Verified, u.City);
            })
            .ToList();
    }

    /// <summary>Закрывает прошедшие сезоны: топ-3 получают бейдж и бонусы.</summary>
    public async Task AwardFinishedSeasonsAsync()
    {
        DateTime now = DateTime.UtcNow;
        DateTime prevStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-1);
        string season = Rules.Season(prevStart);

        if (await db.SeasonAwards.AnyAsync(s => s.Season == season))
        {
            return;
        }

        DateTime prevEnd = prevStart.AddMonths(1);
        var top = await db.Points
            .Where(p => p.Created >= prevStart && p.Created < prevEnd)
            .GroupBy(p => p.UserId)
            .Select(g => new { UserId = g.Key, Points = g.Sum(x => x.Points) })
            .Where(x => x.Points > 0)
            .OrderByDescending(x => x.Points)
            .Take(3)
            .ToListAsync();

        int[] prizes = { 1000, 500, 300 };

        for (int i = 0; i < top.Count; i++)
        {
            var u = await db.Users.FindAsync(top[i].UserId);

            if (u == null) continue;

            await GiveBadgeAsync(u.Id, $"season:{season}:{i + 1}");
            u.Bonus += prizes[i];
            db.WalletTxs.Add(new WalletTx { UserId = u.Id, Amount = prizes[i], Kind = "bonus", Currency = "BONUS", Note = $"Сезон {season}: {i + 1} место" });
        }

        db.SeasonAwards.Add(new SeasonAward { Season = season });
        await db.SaveChangesAsync();
    }

    public async Task<List<QuestView>> QuestsAsync(User u)
    {
        DateTime now = DateTime.UtcNow;
        var done = await db.Requests.AsNoTracking()
            .Where(x => x.Status == "done" && x.VolunteerId == u.Id && x.CompletedAt != null)
            .Select(x => x.CompletedAt!.Value)
            .ToListAsync();

        int today = done.Count(d => d.Date == now.Date);
        int week = done.Count(d => d > now.AddDays(-7));
        int asked = await db.Requests.CountAsync(x => x.OwnerId == u.Id);
        int rated = await db.Requests.CountAsync(x => x.OwnerId == u.Id && x.Rating > 0);
        int friends = await db.Friends.CountAsync(f => f.Accepted && (f.FromId == u.Id || f.ToId == u.Id));
        bool profile = u.Bio != "" && u.City != "";

        var list = new List<QuestView>
        {
            new("checkin", "Заглянуть сегодня", "Отметьтесь в приложении", "каждый день", u.LastCheckIn == DateOnly.FromDateTime(now.AddHours(5)) ? 1 : 0, 1, 1),
            new("today", "Дело дня", "Выполните заявку сегодня", "каждый день", today, 1, 10),
            new("week", "Неделя добра", "Выполните 3 заявки за 7 дней", "неделя", week, 3, 30),
            new("streak", "Огонёк", "Заходите 7 дней подряд", "серия", u.Streak, 7, 50),
            new("first", "Первая помощь", "Выполните первую заявку", "один раз", done.Count, 1, 10),
            new("ten", "Десятка", "Выполните 10 заявок", "один раз", done.Count, 10, 100),
            new("profile", "Знакомство", "Заполните «О себе» и город", "один раз", profile ? 1 : 0, 1, 5),
            new("ask", "Попросить помощи", "Опубликуйте свою заявку", "один раз", asked, 1, 5),
            new("thanks", "Спасибо", "Оцените исполнителя", "один раз", rated, 1, 5),
            new("friends", "Свои люди", "Добавьте 3 друзей", "один раз", friends, 3, 20),
        };

        var claimed = await db.Badges.AsNoTracking().Where(b => b.UserId == u.Id && b.Code.StartsWith("quest:")).Select(b => b.Code).ToListAsync();
        return list.Select(q => q with { Claimed = claimed.Contains(QuestKey(q, now)) }).ToList();
    }

    static string QuestKey(QuestView q, DateTime now) => q.Period switch
    {
        "каждый день" => $"quest:{q.Id}:{now.AddHours(5):yyyy-MM-dd}",
        "неделя" => $"quest:{q.Id}:{now.Year}-w{System.Globalization.ISOWeek.GetWeekOfYear(now)}",
        "серия" => $"quest:{q.Id}:{StreakKey(now)}",
        _ => $"quest:{q.Id}"
    };

    static string StreakKey(DateTime now) => now.ToString("yyyy-MM");

    /// <summary>Забрать награду квеста (очки сезона). Ключ периода не даёт забрать дважды.</summary>
    public async Task<string?> ClaimQuestAsync(User u, string id)
    {
        var q = (await QuestsAsync(u)).FirstOrDefault(x => x.Id == id);

        if (q == null) return "Квест не найден";
        if (q.Progress < q.Goal) return "Квест ещё не выполнен";
        if (q.Claimed) return "Награда уже получена";

        db.Badges.Add(new Badge { UserId = u.Id, Code = QuestKey(q, DateTime.UtcNow) });
        AddPoints(u.Id, q.Reward, "Квест: " + q.Title);
        return null;
    }
}
