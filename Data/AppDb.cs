using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HelpApp.Data;

public class User
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Salt { get; set; } = "";
    public string Hash { get; set; } = "";
    public int Reputation { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;
    public string Bio { get; set; } = "";
    public string City { get; set; } = "";
    public bool Verified { get; set; }
    public bool IsAdmin { get; set; }
    /// <summary>Бонусные тенге: тратятся только на продвижение.</summary>
    public int Bonus { get; set; }
    /// <summary>Заработок исполнителя по платным заявкам, тг.</summary>
    public long Balance { get; set; }
    public int Streak { get; set; }
    public int BestStreak { get; set; }
    public DateOnly? LastCheckIn { get; set; }
    public string? LastMonthlyGift { get; set; }
}

public class Session
{
    public string Id { get; set; } = "";
    public int UserId { get; set; }
    public User? User { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime Expires { get; set; }
    public bool Revoked { get; set; }
    public string Device { get; set; } = "";
}

public class HelpRequest
{
    public int Id { get; set; }
    public int? OwnerId { get; set; }
    public User? Owner { get; set; }
    public int? VolunteerId { get; set; }
    public User? Volunteer { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Address { get; set; } = "";
    public string City { get; set; } = "";
    public string Category { get; set; } = "other";
    public string Need { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.UtcNow;
    /// <summary>awaiting_payment | open | taken | claimed | disputed | done | cancelled</summary>
    public string Status { get; set; } = "open";
    public DateTime? TakenAt { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int RepGained { get; set; }
    public string DisputeReason { get; set; } = "";
    public bool HomeVisit { get; set; }
    public int Rating { get; set; }
    public string Review { get; set; } = "";
    /// <summary>free | paid</summary>
    public string Kind { get; set; } = "free";
    public int Price { get; set; }
    /// <summary>none | pending | held | released | refunded</summary>
    public string Escrow { get; set; } = "none";
    public DateTime? BoostedUntil { get; set; }
    public List<Report> Reports { get; set; } = new();
}

public class Report
{
    public int RequestId { get; set; }
    public int UserId { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public class Payment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int? UserId { get; set; }
    public int? RequestId { get; set; }
    /// <summary>boost | escrow</summary>
    public string Purpose { get; set; } = "";
    public string Plan { get; set; } = "";
    public int Amount { get; set; }
    public int BonusUsed { get; set; }
    public string Currency { get; set; } = "KZT";
    public string Provider { get; set; } = "";
    public string ProviderRef { get; set; } = "";
    public string ConfirmUrl { get; set; } = "";
    /// <summary>pending | paid | failed | cancelled | refunded</summary>
    public string Status { get; set; } = "pending";
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAt { get; set; }
}

public class WalletTx
{
    public int Id { get; set; }
    public int? UserId { get; set; }
    public long Amount { get; set; }
    /// <summary>earning | withdraw | bonus | boost</summary>
    public string Kind { get; set; } = "";
    public string Currency { get; set; } = "KZT";
    /// <summary>done | pending | rejected</summary>
    public string Status { get; set; } = "done";
    public int? RequestId { get; set; }
    public string Note { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public class Friend
{
    public int Id { get; set; }
    public int FromId { get; set; }
    public int ToId { get; set; }
    public bool Accepted { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public class Message
{
    public long Id { get; set; }
    /// <summary>r:{requestId} — чат по заявке, d:{minId}:{maxId} — личный.</summary>
    public string Chat { get; set; } = "";
    public int? SenderId { get; set; }
    public string Text { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public class ChatRead
{
    public int UserId { get; set; }
    public string Chat { get; set; } = "";
    public long LastReadId { get; set; }
}

public class PointEvent
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public int Points { get; set; }
    public string Reason { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public class Badge
{
    public int UserId { get; set; }
    public string Code { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public class SeasonAward
{
    public string Season { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<HelpRequest> Requests => Set<HelpRequest>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<WalletTx> WalletTxs => Set<WalletTx>();
    public DbSet<Friend> Friends => Set<Friend>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<ChatRead> ChatReads => Set<ChatRead>();
    public DbSet<PointEvent> Points => Set<PointEvent>();
    public DbSet<Badge> Badges => Set<Badge>();
    public DbSet<SeasonAward> SeasonAwards => Set<SeasonAward>();

    /// <summary>SQLite не хранит Kind: все даты пишем и читаем как UTC, чтобы клиент получал "...Z".</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        c.Properties<DateTime>().HaveConversion<UtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.Property(x => x.Name).UseCollation("NOCASE").HasMaxLength(20);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasIndex(x => x.Reputation);
        });

        b.Entity<Session>(e =>
        {
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<HelpRequest>(e =>
        {
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Volunteer).WithMany().HasForeignKey(x => x.VolunteerId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Reports).WithOne().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.Status, x.Date });
            e.HasIndex(x => x.OwnerId);
            e.HasIndex(x => x.VolunteerId);
        });

        b.Entity<Report>(e =>
        {
            e.HasKey(x => new { x.RequestId, x.UserId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Payment>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.RequestId);
        });

        b.Entity<WalletTx>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.UserId);
        });

        b.Entity<Friend>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(x => x.FromId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ToId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.FromId, x.ToId }).IsUnique();
        });

        b.Entity<Message>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.Chat, x.Id });
            e.Property(x => x.Text).HasMaxLength(1000);
        });

        b.Entity<ChatRead>(e =>
        {
            e.HasKey(x => new { x.UserId, x.Chat });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PointEvent>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.Created);
            e.HasIndex(x => x.UserId);
        });

        b.Entity<Badge>(e =>
        {
            e.HasKey(x => new { x.UserId, x.Code });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SeasonAward>().HasKey(x => x.Season);
    }
}

public class UtcConverter() : ValueConverter<DateTime, DateTime>(
    v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
