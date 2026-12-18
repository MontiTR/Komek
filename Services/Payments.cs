using HelpApp.Data;
using Microsoft.EntityFrameworkCore;

namespace HelpApp.Services;

public record PaymentInit(string ProviderRef, string ConfirmUrl);

/// <summary>
/// Контракт платёжного шлюза. Чтобы подключить Kaspi Pay / FreedomPay / Stripe:
/// 1) реализуйте этот интерфейс (создание счёта, проверка подписи вебхука, возврат);
/// 2) зарегистрируйте класс в Program.cs и задайте PAYMENT_PROVIDER=имя.
/// Вебхук шлюза приходит на POST /api/payments/webhook/{Name}.
/// </summary>
public interface IPaymentProvider
{
    string Name { get; }
    Task<PaymentInit> CreateAsync(Payment p, string description, string returnUrl, CancellationToken ct);
    /// <summary>Проверяет подпись и возвращает (paymentId, paid). null — запрос не наш или подпись неверна.</summary>
    Task<(string PaymentId, bool Paid)?> ParseWebhookAsync(HttpRequest req, CancellationToken ct);
    Task<bool> RefundAsync(Payment p, CancellationToken ct);
}

/// <summary>Тестовый шлюз: «оплата» подтверждается кнопкой на /pay.html. Деньги не списываются.</summary>
public class MockPaymentProvider : IPaymentProvider
{
    public string Name => "mock";

    public Task<PaymentInit> CreateAsync(Payment p, string description, string returnUrl, CancellationToken ct) =>
        Task.FromResult(new PaymentInit("mock_" + p.Id, $"/pay.html?id={p.Id}&return={Uri.EscapeDataString(returnUrl)}"));

    public Task<(string PaymentId, bool Paid)?> ParseWebhookAsync(HttpRequest req, CancellationToken ct) =>
        Task.FromResult<(string, bool)?>(null);

    public Task<bool> RefundAsync(Payment p, CancellationToken ct) => Task.FromResult(true);
}

/*
 * Пример каркаса реального провайдера (заполните по документации шлюза):
 *
 * public class FreedomPayProvider(HttpClient http, IConfiguration cfg) : IPaymentProvider
 * {
 *     public string Name => "freedompay";
 *     public async Task<PaymentInit> CreateAsync(Payment p, string d, string ret, CancellationToken ct)
 *     {   // POST https://api.freedompay.kz/init_payment.php  pg_amount=p.Amount, pg_order_id=p.Id,
 *         // pg_result_url=https://<host>/api/payments/webhook/freedompay, pg_sig = md5(...SECRET)
 *         ... return new PaymentInit(pg_payment_id, pg_redirect_url);
 *     }
 *     public Task<(string, bool)?> ParseWebhookAsync(HttpRequest req, CancellationToken ct) { проверить pg_sig; }
 *     public Task<bool> RefundAsync(Payment p, CancellationToken ct) { revoke.php }
 * }
 */

public class PaymentService(AppDb db, IPaymentProvider provider)
{
    public string ProviderName => provider.Name;

    /// <summary>Создаёт платёж. Если сумма 0 (всё покрыто бонусами) — сразу проводит.</summary>
    public async Task<(Payment payment, string? confirmUrl)> CreateAsync(
        int userId, string purpose, int requestId, string plan, int amount, int bonusUsed, string description, CancellationToken ct)
    {
        var p = new Payment
        {
            UserId = userId,
            RequestId = requestId,
            Purpose = purpose,
            Plan = plan,
            Amount = amount,
            BonusUsed = bonusUsed,
            Provider = provider.Name
        };
        db.Payments.Add(p);

        if (bonusUsed > 0)
        {
            var u = await db.Users.FirstAsync(x => x.Id == userId, ct);
            u.Bonus -= bonusUsed;
            db.WalletTxs.Add(new WalletTx { UserId = userId, Amount = -bonusUsed, Kind = "boost", Currency = "BONUS", RequestId = requestId, Note = "Оплата бонусами" });
        }

        if (amount == 0)
        {
            p.Provider = "bonus";
            await MarkPaidAsync(p, ct);
            await db.SaveChangesAsync(ct);
            return (p, null);
        }

        var init = await provider.CreateAsync(p, description, $"/#/request/{requestId}", ct);
        p.ProviderRef = init.ProviderRef;
        p.ConfirmUrl = init.ConfirmUrl;
        await db.SaveChangesAsync(ct);
        return (p, init.ConfirmUrl);
    }

    /// <summary>Идемпотентно отмечает платёж оплаченным и применяет его эффект.</summary>
    public async Task MarkPaidAsync(Payment p, CancellationToken ct)
    {
        if (p.Status == "paid")
        {
            return;
        }

        p.Status = "paid";
        p.PaidAt = DateTime.UtcNow;

        var r = p.RequestId == null ? null : await db.Requests.FirstOrDefaultAsync(x => x.Id == p.RequestId, ct);

        if (r == null)
        {
            return;
        }

        if (p.Purpose == "boost")
        {
            var plan = Rules.BoostPlans.First(x => x.Code == p.Plan);
            DateTime from = r.BoostedUntil > DateTime.UtcNow ? r.BoostedUntil.Value : DateTime.UtcNow;
            r.BoostedUntil = from.AddHours(plan.Hours);
        }
        else if (p.Purpose == "escrow" && r.Status == "awaiting_payment")
        {
            r.Escrow = "held";
            r.Status = "open";
            r.Date = DateTime.UtcNow;
        }
    }

    public async Task CancelAsync(Payment p, CancellationToken ct)
    {
        if (p.Status != "pending")
        {
            return;
        }

        p.Status = "cancelled";

        if (p.BonusUsed > 0 && p.UserId != null)
        {
            var u = await db.Users.FirstAsync(x => x.Id == p.UserId, ct);
            u.Bonus += p.BonusUsed;
            db.WalletTxs.Add(new WalletTx { UserId = u.Id, Amount = p.BonusUsed, Kind = "bonus", Currency = "BONUS", Note = "Возврат бонусов" });
        }
    }

    /// <summary>Возврат эскроу заказчику (отмена/проигранный спор).</summary>
    public async Task RefundEscrowAsync(HelpRequest r, CancellationToken ct)
    {
        if (r.Escrow != "held")
        {
            return;
        }

        var p = await db.Payments.FirstOrDefaultAsync(x => x.RequestId == r.Id && x.Purpose == "escrow" && x.Status == "paid", ct);

        if (p != null && await provider.RefundAsync(p, ct))
        {
            p.Status = "refunded";
        }

        r.Escrow = "refunded";
    }

    /// <summary>Выплата исполнителю за вычетом комиссии по его рангу.</summary>
    public void ReleaseEscrow(HelpRequest r, User volunteer)
    {
        if (r.Escrow != "held")
        {
            return;
        }

        int pct = Rules.RankOf(volunteer.Reputation).CommissionPct;
        long net = r.Price - (long)Math.Round(r.Price * pct / 100.0);
        volunteer.Balance += net;
        r.Escrow = "released";
        db.WalletTxs.Add(new WalletTx
        {
            UserId = volunteer.Id, Amount = net, Kind = "earning", RequestId = r.Id,
            Note = $"Заявка #{r.Id}: {r.Price} тг − комиссия {pct}%"
        });
    }

    public Task<(string PaymentId, bool Paid)?> ParseWebhookAsync(HttpRequest req, CancellationToken ct) =>
        provider.ParseWebhookAsync(req, ct);
}
