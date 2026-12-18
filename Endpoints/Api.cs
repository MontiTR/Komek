using HelpApp.Data;
using HelpApp.Services;
using Microsoft.EntityFrameworkCore;

namespace HelpApp.Endpoints;

public record AuthBody(string? Name, string? Password, bool AgreeTerms, bool AgreePd);
public record PasswordBody(string? Password);
public record ProfileBody(string? Bio, string? City);
public record ReasonBody(string? Reason);
public record RateBody(int Stars, string? Text);
public record BoostBody(string? Plan, bool UseBonus);
public record MockPayBody(bool Success);
public record WithdrawBody(int Amount, string? Details);
public record MessageBody(string? Text);

public static class Api
{
    static IResult Err(string msg, int code = 400) => Results.Json(msg, statusCode: code);
    static readonly IResult NeedLogin = Results.Json("Войдите в аккаунт", statusCode: 401);

    /// <summary>Выполняет изменение под общим замком и одной транзакцией SaveChanges.</summary>
    static async Task<IResult> Mutate(HttpContext ctx, AppDb db, Func<User, Task<object?>> action)
    {
        await WriteGate.Lock.WaitAsync(ctx.RequestAborted);
        try
        {
            var u = await db.Users.FindAsync(ctx.User.Uid());
            if (u == null) return NeedLogin;

            object? res = await action(u);
            if (res is string err) return Err(err);
            if (res is IResult r) return r;

            await db.SaveChangesAsync();
            return res == null ? Results.Ok() : Results.Ok(res);
        }
        finally
        {
            WriteGate.Lock.Release();
        }
    }

    static async Task<object?> Wrap(Task<string?> t) => await t;

    static int? OptUid(HttpContext ctx) => ctx.User.Identity?.IsAuthenticated == true ? ctx.User.Uid() : null;

    static async Task<bool> IsAdminAsync(HttpContext ctx, AppDb db)
    {
        int? id = OptUid(ctx);
        return id != null && await db.Users.AnyAsync(u => u.Id == id && u.IsAdmin);
    }

    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        var auth = api.MapGroup("").RequireAuthorization();

        // ---------- Авторизация ----------
        api.MapPost("/auth/register", async (AuthBody b, AppDb db, AuthService svc, HttpContext ctx, IConfiguration cfg) =>
        {
            string name = (b.Name ?? "").Trim(), pass = b.Password ?? "";

            if (!b.AgreeTerms || !b.AgreePd) return Err("Нужно принять соглашение и согласие на обработку персональных данных");
            if (name.Length is < 3 or > 20 || !name.All(c => char.IsLetterOrDigit(c) || c == '_')) return Err("Имя: 3–20 символов, буквы, цифры и _");
            if (pass.Length < 8) return Err("Пароль: минимум 8 символов");

            await WriteGate.Lock.WaitAsync();
            try
            {
                if (await db.Users.AnyAsync(u => u.Name == name)) return Err("Такое имя уже занято");

                var (salt, hash) = AuthService.NewHash(pass);
                bool isAdmin = (cfg["ADMIN_NAMES"] ?? "").Split(',', StringSplitOptions.TrimEntries).Contains(name, StringComparer.OrdinalIgnoreCase);
                var u = new User { Name = name, Salt = salt, Hash = hash, Bonus = 200, IsAdmin = isAdmin };
                db.Users.Add(u);
                await db.SaveChangesAsync();
                db.WalletTxs.Add(new WalletTx { UserId = u.Id, Amount = 200, Kind = "bonus", Currency = "BONUS", Note = "Приветственный бонус" });
                await db.SaveChangesAsync();

                return Results.Ok(new { token = await svc.IssueAsync(u, ctx.Request.Headers.UserAgent.ToString()), name = u.Name });
            }
            finally
            {
                WriteGate.Lock.Release();
            }
        }).RequireRateLimiting("auth");

        api.MapPost("/auth/login", async (AuthBody b, AppDb db, AuthService svc, HttpContext ctx) =>
        {
            string name = (b.Name ?? "").Trim();
            var u = await db.Users.FirstOrDefaultAsync(x => x.Name == name);

            if (u == null || !AuthService.Check(u, b.Password ?? "")) return Err("Неверное имя или пароль");

            return Results.Ok(new { token = await svc.IssueAsync(u, ctx.Request.Headers.UserAgent.ToString()), name = u.Name });
        }).RequireRateLimiting("auth");

        auth.MapPost("/auth/logout", async (HttpContext ctx, AppDb db) =>
        {
            string sid = ctx.User.Sid();
            await db.Sessions.Where(s => s.Id == sid).ExecuteUpdateAsync(s => s.SetProperty(x => x.Revoked, true));
            return Results.Ok();
        });

        // ---------- Я ----------
        auth.MapGet("/me", async (HttpContext ctx, AppDb db) =>
        {
            var u = await db.Users.FindAsync(ctx.User.Uid());
            if (u == null) return NeedLogin;

            if (u.LastSeen < DateTime.UtcNow.AddMinutes(-5))
            {
                u.LastSeen = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }

            var rank = Rules.RankOf(u.Reputation);
            var next = Rules.NextRank(u.Reputation);
            var badges = await db.Badges.AsNoTracking().Where(b => b.UserId == u.Id && !b.Code.StartsWith("quest:")).Select(b => b.Code).ToListAsync();
            int pendingFriends = await db.Friends.CountAsync(f => f.ToId == u.Id && !f.Accepted);
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));

            return Results.Ok(new
            {
                u.Id, u.Name, u.Reputation, u.Verified, u.Bio, u.City, u.Bonus, u.Balance, u.Streak, u.BestStreak, u.IsAdmin,
                checkedInToday = u.LastCheckIn == today,
                rank, next = next == null ? null : new { next.Title, next.Icon, need = next.MinRep - u.Reputation },
                badges = badges.Select(c => new { code = c, title = Rules.BadgeTitle(c), icon = Rules.BadgeIcon(c) }),
                pendingFriends
            });
        });

        auth.MapDelete("/me", ([Microsoft.AspNetCore.Mvc.FromBody] PasswordBody b, HttpContext ctx, AppDb db, HelpService svc) =>
            Mutate(ctx, db, async u =>
            {
                if (!AuthService.Check(u, b.Password ?? "")) return "Неверный пароль";
                return await svc.DeleteAccountAsync(u, ctx.RequestAborted);
            }));

        auth.MapPost("/me/checkin", (HttpContext ctx, AppDb db, Gamification game) =>
            Mutate(ctx, db, async u => await game.CheckInAsync(u)));

        auth.MapPut("/profile", (ProfileBody b, HttpContext ctx, AppDb db) =>
            Mutate(ctx, db, u =>
            {
                string bio = (b.Bio ?? "").Trim(), city = (b.City ?? "").Trim();
                u.Bio = bio.Length > 300 ? bio[..300] : bio;
                u.City = city.Length > 40 ? city[..40] : city;
                return Task.FromResult<object?>(null);
            }));

        api.MapGet("/profile/{name}", async (string name, AppDb db) =>
        {
            var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Name == name);
            if (u == null) return Err("Профиль не найден", 404);

            var rated = await db.Requests.Where(x => x.Status == "done" && x.VolunteerId == u.Id).Select(x => x.Rating).ToListAsync();
            var badges = await db.Badges.Where(b => b.UserId == u.Id && !b.Code.StartsWith("quest:")).Select(b => b.Code).ToListAsync();
            var stars = rated.Where(x => x > 0).ToList();
            var rank = Rules.RankOf(u.Reputation);

            return Results.Ok(new
            {
                u.Name, u.Bio, u.City, u.Reputation, u.Verified, u.Streak, u.Created,
                rank = rank.Title, rankIcon = rank.Icon,
                doneCount = rated.Count, ratingCount = stars.Count, rating = stars.Count == 0 ? 0 : Math.Round(stars.Average(), 1),
                badges = badges.Select(c => new { code = c, title = Rules.BadgeTitle(c), icon = Rules.BadgeIcon(c) })
            });
        });

        api.MapGet("/config", (PaymentService pay) => Results.Ok(new
        {
            ranks = Rules.Ranks.Select(r => r with { MinRep = Math.Max(r.MinRep, -999) }),
            boostPlans = Rules.BoostPlans,
            categories = Rules.Categories,
            rules = new
            {
                Rules.TakeHours, Rules.ConfirmHours, Rules.WeekRepCap, Rules.PairDays, Rules.LostDisputePenalty,
                Rules.AbandonPenalty, Rules.ReleasePenalty, Rules.MinPrice, Rules.MaxPrice, Rules.MinWithdraw
            },
            paymentProvider = pay.ProviderName
        }));

        // ---------- Заявки ----------
        api.MapGet("/requests", async (HttpContext ctx, AppDb db, HelpService svc, string? filter, string? kind, string? city, string? category) =>
            Results.Ok(await svc.FeedAsync(OptUid(ctx), await IsAdminAsync(ctx, db), filter ?? "open", kind, city, category)));

        api.MapGet("/requests/{id:int}", async (int id, HttpContext ctx, AppDb db, HelpService svc) =>
            await svc.GetAsync(id, OptUid(ctx), await IsAdminAsync(ctx, db)) is { } v ? Results.Ok(v) : Err("Заявка не найдена", 404));

        auth.MapPost("/requests", (NewRequest d, HttpContext ctx, AppDb db, HelpService svc) =>
            Mutate(ctx, db, async u =>
            {
                var (error, id, payUrl) = await svc.AddAsync(u, d, ctx.RequestAborted);
                return error ?? (object)new { id, payUrl };
            }));

        auth.MapPost("/requests/{id:int}/{action:regex(^(take|release|claim|confirm|cancel|report)$)}",
            (int id, string action, HttpContext ctx, AppDb db, HelpService svc) =>
                Mutate(ctx, db, u => Wrap(action switch
                {
                    "take" => svc.TakeAsync(id, u),
                    "release" => svc.ReleaseAsync(id, u),
                    "claim" => svc.ClaimAsync(id, u),
                    "confirm" => svc.ConfirmAsync(id, u),
                    "cancel" => svc.CancelAsync(id, u, ctx.RequestAborted),
                    _ => svc.ReportAsync(id, u)
                })));

        auth.MapPost("/requests/{id:int}/dispute", (int id, ReasonBody b, HttpContext ctx, AppDb db, HelpService svc) =>
            Mutate(ctx, db, u => Wrap(svc.DisputeAsync(id, u, b.Reason))));

        auth.MapPost("/requests/{id:int}/rate", (int id, RateBody b, HttpContext ctx, AppDb db, HelpService svc) =>
            Mutate(ctx, db, u => Wrap(svc.RateAsync(id, u, b.Stars, b.Text))));

        auth.MapPost("/requests/{id:int}/boost", (int id, BoostBody b, HttpContext ctx, AppDb db, HelpService svc) =>
            Mutate(ctx, db, async u =>
            {
                var (error, payUrl) = await svc.BoostAsync(id, u, b.Plan ?? "", b.UseBonus, ctx.RequestAborted);
                return error ?? (object)new { payUrl };
            }));

        auth.MapPost("/requests/{id:int}/pay", (int id, HttpContext ctx, AppDb db, PaymentService pay) =>
            Mutate(ctx, db, async u =>
            {
                var r = await db.Requests.FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == u.Id && x.Status == "awaiting_payment");
                if (r == null) return "Заявка не ожидает оплаты";
                var p = await db.Payments.FirstOrDefaultAsync(x => x.RequestId == id && x.Purpose == "escrow" && x.Status == "pending");
                if (p != null && p.ConfirmUrl != "") return new { payUrl = p.ConfirmUrl };
                var (_, url) = await pay.CreateAsync(u.Id, "escrow", r.Id, "", r.Price, 0, $"Оплата заявки #{r.Id}", ctx.RequestAborted);
                return new { payUrl = url };
            }));

        auth.MapGet("/boost/prices", async (HttpContext ctx, AppDb db) =>
        {
            var u = await db.Users.FindAsync(ctx.User.Uid());
            if (u == null) return NeedLogin;
            int discount = Rules.RankOf(u.Reputation).BoostDiscount;
            return Results.Ok(new { discount, bonus = u.Bonus, plans = Rules.BoostPlans.Select(p => new { p.Code, p.Title, p.Hours, basePrice = p.Price, price = HelpService.PriceFor(p, u) }) });
        });

        // ---------- Платежи ----------
        auth.MapGet("/payments/{id}", async (string id, HttpContext ctx, AppDb db) =>
        {
            int uid = ctx.User.Uid();
            var p = await db.Payments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.UserId == uid);
            return p == null ? Err("Платёж не найден", 404) : Results.Ok(new { p.Id, p.Purpose, p.Plan, p.Amount, p.BonusUsed, p.Status, p.RequestId, p.Provider });
        });

        auth.MapPost("/payments/{id}/mock-confirm", (string id, MockPayBody b, HttpContext ctx, AppDb db, PaymentService pay) =>
            Mutate(ctx, db, async u =>
            {
                var p = await db.Payments.FirstOrDefaultAsync(x => x.Id == id && x.UserId == u.Id);
                if (p == null || p.Provider != "mock") return "Платёж не найден";
                if (p.Status != "pending") return "Платёж уже обработан";

                if (b.Success) await pay.MarkPaidAsync(p, ctx.RequestAborted);
                else await pay.CancelAsync(p, ctx.RequestAborted);
                return new { p.Status, p.RequestId };
            }));

        api.MapPost("/payments/webhook/{provider}", async (string provider, HttpContext ctx, AppDb db, PaymentService pay) =>
        {
            if (provider != pay.ProviderName) return Results.NotFound();
            var res = await pay.ParseWebhookAsync(ctx.Request, ctx.RequestAborted);
            if (res == null) return Results.BadRequest();

            await WriteGate.Lock.WaitAsync();
            try
            {
                var p = await db.Payments.FirstOrDefaultAsync(x => x.Id == res.Value.PaymentId);
                if (p == null) return Results.NotFound();
                if (res.Value.Paid) await pay.MarkPaidAsync(p, ctx.RequestAborted);
                else await pay.CancelAsync(p, ctx.RequestAborted);
                await db.SaveChangesAsync();
                return Results.Ok();
            }
            finally
            {
                WriteGate.Lock.Release();
            }
        });

        // ---------- Кошелёк ----------
        auth.MapGet("/wallet", async (HttpContext ctx, AppDb db) =>
        {
            var u = await db.Users.FindAsync(ctx.User.Uid());
            if (u == null) return NeedLogin;
            var txs = await db.WalletTxs.AsNoTracking().Where(t => t.UserId == u.Id).OrderByDescending(t => t.Id).Take(50).ToListAsync();
            return Results.Ok(new { u.Balance, u.Bonus, commission = Rules.RankOf(u.Reputation).CommissionPct, txs });
        });

        auth.MapPost("/wallet/withdraw", (WithdrawBody b, HttpContext ctx, AppDb db) =>
            Mutate(ctx, db, u =>
            {
                string details = (b.Details ?? "").Trim();
                if (b.Amount < Rules.MinWithdraw) return Task.FromResult<object?>($"Минимум для вывода — {Rules.MinWithdraw} тг");
                if (b.Amount > u.Balance) return Task.FromResult<object?>("Недостаточно средств");
                if (details.Length is < 5 or > 100) return Task.FromResult<object?>("Укажите реквизиты (например, номер Kaspi)");

                u.Balance -= b.Amount;
                db.WalletTxs.Add(new WalletTx { UserId = u.Id, Amount = -b.Amount, Kind = "withdraw", Status = "pending", Note = details });
                return Task.FromResult<object?>(null);
            }));

        // ---------- Квесты, серии, лидерборды ----------
        auth.MapGet("/quests", async (HttpContext ctx, AppDb db, Gamification game) =>
            await db.Users.FindAsync(ctx.User.Uid()) is { } u ? Results.Ok(new { streak = u.Streak, quests = await game.QuestsAsync(u) }) : NeedLogin);

        auth.MapPost("/quests/{id}/claim", (string id, HttpContext ctx, AppDb db, Gamification game) =>
            Mutate(ctx, db, u => Wrap(game.ClaimQuestAsync(u, id))));

        api.MapGet("/leaderboard", async (Gamification game, string? period, string? city) =>
            Results.Ok(new
            {
                period = period ?? "week",
                season = Rules.Season(DateTime.UtcNow),
                seasonEnds = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1),
                prizes = new[] { 1000, 500, 300 },
                rows = await game.LeaderboardAsync(period ?? "week", city)
            }));

        // ---------- Друзья ----------
        auth.MapGet("/friends", async (HttpContext ctx, AppDb db) =>
        {
            int me = ctx.User.Uid();
            var links = await db.Friends.AsNoTracking().Where(f => f.FromId == me || f.ToId == me).ToListAsync();
            var ids = links.Select(f => f.FromId == me ? f.ToId : f.FromId).ToList();
            var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);

            object Row(Friend f)
            {
                var u = users[f.FromId == me ? f.ToId : f.FromId];
                var r = Rules.RankOf(u.Reputation);
                return new { u.Id, u.Name, u.City, u.Verified, rank = r.Title, rankIcon = r.Icon, u.Streak, chat = ChatKey(me, u.Id), online = u.LastSeen > DateTime.UtcNow.AddMinutes(-10) };
            }

            return Results.Ok(new
            {
                friends = links.Where(f => f.Accepted && users.ContainsKey(f.FromId == me ? f.ToId : f.FromId)).Select(Row),
                incoming = links.Where(f => !f.Accepted && f.ToId == me && users.ContainsKey(f.FromId)).Select(Row),
                outgoing = links.Where(f => !f.Accepted && f.FromId == me && users.ContainsKey(f.ToId)).Select(Row)
            });
        });

        auth.MapPost("/friends/{name}", (string name, HttpContext ctx, AppDb db, Gamification game) =>
            Mutate(ctx, db, async u =>
            {
                var other = await db.Users.FirstOrDefaultAsync(x => x.Name == name);
                if (other == null || other.Id == u.Id) return "Пользователь не найден";

                var link = await db.Friends.FirstOrDefaultAsync(f => (f.FromId == u.Id && f.ToId == other.Id) || (f.FromId == other.Id && f.ToId == u.Id));

                if (link == null)
                {
                    db.Friends.Add(new Friend { FromId = u.Id, ToId = other.Id });
                    return new { status = "sent" };
                }

                if (!link.Accepted && link.ToId == u.Id)
                {
                    link.Accepted = true;
                    int count = await db.Friends.CountAsync(f => f.Accepted && (f.FromId == u.Id || f.ToId == u.Id)) + 1;
                    if (count >= 5) await game.GiveBadgeAsync(u.Id, "friendly");
                    return new { status = "accepted" };
                }

                return link.Accepted ? "Вы уже друзья" : "Заявка уже отправлена";
            }));

        auth.MapDelete("/friends/{name}", (string name, HttpContext ctx, AppDb db) =>
            Mutate(ctx, db, async u =>
            {
                var other = await db.Users.FirstOrDefaultAsync(x => x.Name == name);
                if (other == null) return "Пользователь не найден";
                await db.Friends.Where(f => (f.FromId == u.Id && f.ToId == other.Id) || (f.FromId == other.Id && f.ToId == u.Id)).ExecuteDeleteAsync();
                return null;
            }));

        // ---------- Чаты ----------
        auth.MapGet("/chats", async (HttpContext ctx, AppDb db) =>
        {
            int me = ctx.User.Uid();
            var reqs = await db.Requests.AsNoTracking().Include(r => r.Owner).Include(r => r.Volunteer)
                .Where(r => r.VolunteerId != null && (r.OwnerId == me || r.VolunteerId == me))
                .OrderByDescending(r => r.Id).Take(50).ToListAsync();
            var friends = await db.Friends.AsNoTracking().Where(f => f.Accepted && (f.FromId == me || f.ToId == me)).ToListAsync();
            var fIds = friends.Select(f => f.FromId == me ? f.ToId : f.FromId).ToList();
            var fUsers = await db.Users.AsNoTracking().Where(u => fIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);

            var chats = reqs.Select(r => (key: $"r:{r.Id}", title: $"#{r.Id} · {(r.OwnerId == me ? r.Volunteer?.Name : r.Owner?.Name) ?? "—"}", sub: r.Need))
                .Concat(fIds.Where(fUsers.ContainsKey).Select(id => (key: ChatKey(me, id), title: fUsers[id], sub: "Личный чат")))
                .ToList();

            var keys = chats.Select(c => c.key).ToList();
            var last = await db.Messages.AsNoTracking().Where(m => keys.Contains(m.Chat))
                .GroupBy(m => m.Chat).Select(g => g.OrderByDescending(m => m.Id).First()).ToListAsync();
            var reads = await db.ChatReads.AsNoTracking().Where(c => c.UserId == me && keys.Contains(c.Chat)).ToDictionaryAsync(c => c.Chat, c => c.LastReadId);
            var incoming = await db.Messages.AsNoTracking().Where(m => keys.Contains(m.Chat) && m.SenderId != me)
                .Select(m => new { m.Chat, m.Id }).ToListAsync();

            return Results.Ok(chats.Select(c =>
            {
                var l = last.FirstOrDefault(m => m.Chat == c.key);
                long read = reads.GetValueOrDefault(c.key);
                int un = incoming.Count(x => x.Chat == c.key && x.Id > read);
                return new { c.key, c.title, sub = c.sub.Length > 60 ? c.sub[..60] + "…" : c.sub, last = l?.Text, lastAt = l?.Created, unread = un };
            }).OrderByDescending(c => c.lastAt ?? DateTime.MinValue));
        });

        auth.MapGet("/chats/{key}/messages", async (string key, long? after, HttpContext ctx, AppDb db) =>
        {
            int me = ctx.User.Uid();
            if (!await CanAccessChat(db, key, me, write: false)) return Err("Нет доступа к чату", 403);

            long from = after ?? 0;
            var msgs = await db.Messages.AsNoTracking().Where(m => m.Chat == key && m.Id > from)
                .OrderByDescending(m => m.Id).Take(100).ToListAsync();
            msgs.Reverse();
            var ids = msgs.Where(m => m.SenderId != null).Select(m => m.SenderId!.Value).Distinct().ToList();
            var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);

            if (msgs.Count > 0)
            {
                var read = await db.ChatReads.FindAsync(me, key);
                if (read == null) db.ChatReads.Add(new ChatRead { UserId = me, Chat = key, LastReadId = msgs[^1].Id });
                else read.LastReadId = Math.Max(read.LastReadId, msgs[^1].Id);
                await db.SaveChangesAsync();
            }

            return Results.Ok(msgs.Select(m => new
            {
                m.Id, m.Text, m.Created, mine = m.SenderId == me, system = m.SenderId == null,
                from = m.SenderId == null ? "" : names.GetValueOrDefault(m.SenderId.Value, "Удалённый пользователь")
            }));
        });

        auth.MapPost("/chats/{key}/messages", (string key, MessageBody b, HttpContext ctx, AppDb db) =>
            Mutate(ctx, db, async u =>
            {
                string text = (b.Text ?? "").Trim();
                if (text.Length is 0 or > 1000) return "Сообщение: 1–1000 символов";
                if (!await CanAccessChat(db, key, u.Id, write: true)) return Err("Нет доступа к чату", 403);

                var since = DateTime.UtcNow.AddMinutes(-1);
                if (await db.Messages.CountAsync(m => m.SenderId == u.Id && m.Created > since) >= 20) return "Слишком много сообщений, подождите минуту";

                db.Messages.Add(new Message { Chat = key, SenderId = u.Id, Text = text });
                return null;
            })).RequireRateLimiting("chat");

        // ---------- Админ ----------
        var admin = auth.MapGroup("/admin").AddEndpointFilter(async (ctx, next) =>
            await IsAdminAsync(ctx.HttpContext, ctx.HttpContext.RequestServices.GetRequiredService<AppDb>())
                ? await next(ctx)
                : Err("Только для администратора", 403));

        admin.MapGet("/stats", async (AppDb db) =>
        {
            var week = DateTime.UtcNow.AddDays(-7);
            return Results.Ok(new
            {
                users = await db.Users.CountAsync(),
                newUsersWeek = await db.Users.CountAsync(u => u.Created > week),
                activeWeek = await db.Users.CountAsync(u => u.LastSeen > week),
                verified = await db.Users.CountAsync(u => u.Verified),
                requests = await db.Requests.CountAsync(),
                open = await db.Requests.CountAsync(r => r.Status == "open"),
                done = await db.Requests.CountAsync(r => r.Status == "done"),
                paid = await db.Requests.CountAsync(r => r.Kind == "paid"),
                revenueBoost = await db.Payments.Where(p => p.Status == "paid" && p.Purpose == "boost").SumAsync(p => (int?)p.Amount) ?? 0,
                gmv = await db.Payments.Where(p => p.Status == "paid" && p.Purpose == "escrow").SumAsync(p => (int?)p.Amount) ?? 0,
                reported = await db.Requests.CountAsync(r => r.Reports.Any())
            });
        });

        admin.MapGet("/queue", async (AppDb db, HelpService svc) =>
        {
            var ids = await db.Requests.Where(r => r.Status == "disputed" || r.Reports.Any()).OrderByDescending(r => r.Id).Select(r => r.Id).Take(100).ToListAsync();
            var list = new List<RequestView>();
            foreach (int id in ids) list.Add((await svc.GetAsync(id, null, true))!);
            return Results.Ok(list);
        });

        admin.MapPost("/requests/{id:int}/resolve/{winner}", (int id, string winner, HttpContext ctx, AppDb db, HelpService svc) =>
            Mutate(ctx, db, _ => Wrap(svc.ResolveAsync(id, winner, ctx.RequestAborted))));

        admin.MapPost("/verify/{name}", (string name, HttpContext ctx, AppDb db, Gamification game) =>
            Mutate(ctx, db, async _ =>
            {
                var u = await db.Users.FirstOrDefaultAsync(x => x.Name == name);
                if (u == null) return "Пользователь не найден";
                u.Verified = !u.Verified;
                if (u.Verified) await game.GiveBadgeAsync(u.Id, "verified");
                return new { u.Verified };
            }));

        admin.MapGet("/withdrawals", async (AppDb db) =>
            Results.Ok(await db.WalletTxs.AsNoTracking().Where(t => t.Kind == "withdraw" && t.Status == "pending").OrderBy(t => t.Id).ToListAsync()));

        admin.MapPost("/withdrawals/{id:int}/{decision:regex(^(approve|reject)$)}", (int id, string decision, HttpContext ctx, AppDb db) =>
            Mutate(ctx, db, async _ =>
            {
                var t = await db.WalletTxs.FirstOrDefaultAsync(x => x.Id == id && x.Kind == "withdraw" && x.Status == "pending");
                if (t == null) return "Заявка на вывод не найдена";

                if (decision == "approve") t.Status = "done";
                else
                {
                    t.Status = "rejected";
                    if (t.UserId != null && await db.Users.FindAsync(t.UserId.Value) is { } u) u.Balance += -t.Amount;
                }
                return null;
            }));
    }

    public static string ChatKey(int a, int b) => $"d:{Math.Min(a, b)}:{Math.Max(a, b)}";

    static async Task<bool> CanAccessChat(AppDb db, string key, int me, bool write)
    {
        string[] p = key.Split(':');

        if (p.Length == 2 && p[0] == "r" && int.TryParse(p[1], out int rid))
        {
            var r = await db.Requests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == rid);
            if (r == null || r.VolunteerId == null || (r.OwnerId != me && r.VolunteerId != me)) return false;
            return !write || r.Status is "taken" or "claimed" or "disputed" or "done";
        }

        if (p.Length == 3 && p[0] == "d" && int.TryParse(p[1], out int a) && int.TryParse(p[2], out int b) && a < b && (a == me || b == me))
        {
            int other = a == me ? b : a;
            return await db.Friends.AnyAsync(f => f.Accepted && ((f.FromId == me && f.ToId == other) || (f.FromId == other && f.ToId == me)));
        }

        return false;
    }
}
