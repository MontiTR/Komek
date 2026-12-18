namespace HelpApp.Services;

/// <summary>Ранг и его привилегии. Всё, что «даёт» репутация, описано здесь.</summary>
public record Rank(
    string Code, string Title, string Icon, int MinRep,
    int MaxTasks, int MaxRequests, int BoostDiscount, int CommissionPct,
    int FeedPriority, bool CanPaid, bool CanHomeVisit, int MonthlyBonus);

public record BoostPlan(string Code, string Title, int Price, int Hours);

public record BadgeInfo(string Code, string Title, string Icon);

public static class Rules
{
    public const int TakeHours = 24;
    public const int ConfirmHours = 72;
    public const int WeekRepCap = 7;
    public const int PairDays = 30;
    public const int LostDisputePenalty = 5;
    public const int AbandonPenalty = 2;
    public const int ReleasePenalty = 1;
    public const int HideAfterReports = 3;
    public const int MinPrice = 500;
    public const int MaxPrice = 200_000;
    public const int MinWithdraw = 1_000;
    public const int SessionDays = 30;

    public static readonly Rank[] Ranks =
    {
        new("low",      "Низкая репутация", "⚠️", int.MinValue, 1, 2,  0, 15, 0, false, false, 0),
        new("novice",   "Новичок",          "🌱", 0,            1, 3,  0, 15, 0, false, false, 0),
        new("helper",   "Помощник",         "🤝", 5,            2, 5,  10, 12, 1, true,  true,  0),
        new("reliable", "Надёжный",         "🛡️", 15,           3, 7,  20, 10, 2, true,  true,  0),
        new("hero",     "Герой",            "🦸", 40,           5, 10, 30, 8,  3, true,  true,  200),
        new("legend",   "Легенда",          "👑", 100,          7, 15, 50, 5,  4, true,  true,  500),
    };

    public static Rank RankOf(int rep) => Ranks.Last(r => rep >= r.MinRep);

    public static Rank? NextRank(int rep) => Ranks.FirstOrDefault(r => r.MinRep > rep);

    public static readonly BoostPlan[] BoostPlans =
    {
        new("day",  "Поднять на 24 часа", 200, 24),
        new("top3", "Топ на 3 дня",       500, 72),
        new("week", "Топ на неделю",      1000, 168),
    };

    public static readonly string[] Categories =
        { "shop", "transport", "home", "pets", "tech", "elderly", "study", "other" };

    public static readonly BadgeInfo[] Badges =
    {
        new("first_help", "Первая помощь", "🎉"),
        new("help_10",    "10 добрых дел", "🔟"),
        new("help_50",    "50 добрых дел", "🏅"),
        new("streak_7",   "Неделя подряд", "🔥"),
        new("streak_30",  "Месяц подряд",  "☄️"),
        new("five_star",  "Пять звёзд",    "⭐"),
        new("friendly",   "Душа компании", "👥"),
        new("verified",   "Проверенный",   "✅"),
    };

    public static string BadgeTitle(string code)
    {
        if (code.StartsWith("season:"))
        {
            // season:2026-11:1
            string[] p = code.Split(':');
            return p.Length == 3 ? $"Сезон {p[1]}: {p[2]} место" : code;
        }

        return Badges.FirstOrDefault(b => b.Code == code)?.Title ?? code;
    }

    public static string BadgeIcon(string code)
    {
        if (code.StartsWith("season:"))
        {
            return code.EndsWith(":1") ? "🥇" : code.EndsWith(":2") ? "🥈" : "🥉";
        }

        return Badges.FirstOrDefault(b => b.Code == code)?.Icon ?? "🏷️";
    }

    public static string Season(DateTime utc) => utc.ToString("yyyy-MM");

    /// <summary>Очки сезона за выполнение: платные дают меньше, чтобы лидерборд оставался про взаимопомощь.</summary>
    public static int PointsForDone(bool paid, bool repCounted) => !repCounted ? 0 : paid ? 5 : 10;

    public static int StreakPoints(int streak) => Math.Min(streak, 5);

    /// <summary>Бонус (бонусные тг) за длину серии в этот день.</summary>
    public static int StreakBonus(int streak) => streak switch
    {
        3 => 20,
        7 => 50,
        14 => 100,
        30 => 200,
        _ => streak > 30 && streak % 30 == 0 ? 200 : 0
    };
}
