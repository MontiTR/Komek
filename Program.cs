using System.Threading.RateLimiting;
using HelpApp.Data;
using HelpApp.Endpoints;
using HelpApp.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration; // читает appsettings + переменные окружения
bool prod = builder.Environment.IsProduction();

builder.WebHost.UseUrls("http://0.0.0.0:" + (cfg["PORT"] ?? "8080"));

// ---------- БД ----------
string dbPath = cfg["DB_PATH"] ?? "App_Data/komek.db";
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
builder.Services.AddDbContext<AppDb>(o => o.UseSqlite($"Data Source={dbPath};Cache=Shared"));

// ---------- Аутентификация: JWT + сессия в БД (отзыв при выходе/удалении) ----------
var authOpt = new AuthOptions { Key = AuthService.LoadKey(cfg["JWT_SECRET"], prod) };
builder.Services.AddSingleton(authOpt);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = AuthOptions.Issuer,
        ValidAudience = AuthOptions.Audience,
        IssuerSigningKey = authOpt.SigningKey,
        ClockSkew = TimeSpan.FromMinutes(1),
        NameClaimType = "name"
    };
    o.Events = new JwtBearerEvents
    {
        OnTokenValidated = async ctx =>
        {
            string sid = ctx.Principal?.FindFirst("sid")?.Value ?? "";
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDb>();
            bool alive = await db.Sessions.AnyAsync(s => s.Id == sid && !s.Revoked && s.Expires > DateTime.UtcNow);
            if (!alive) ctx.Fail("Session revoked");
        },
        OnChallenge = async ctx =>
        {
            ctx.HandleResponse();
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync("Войдите в аккаунт");
        }
    };
});
builder.Services.AddAuthorization();

// ---------- CORS (для веб-клиентов на других доменах; PWA/TWA работают с того же origin) ----------
string[] origins = (cfg["CORS_ORIGINS"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    if (origins.Length > 0) p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod();
}));

// ---------- Rate limiting ----------
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.OnRejected = async (ctx, ct) => await ctx.HttpContext.Response.WriteAsJsonAsync("Слишком много запросов, попробуйте позже", ct);

    static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(c =>
        c.Request.Path.StartsWithSegments("/api")
            ? RateLimitPartition.GetFixedWindowLimiter(Ip(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetNoLimiter("static"));

    o.AddPolicy("auth", c => RateLimitPartition.GetFixedWindowLimiter(Ip(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(5) }));
    o.AddPolicy("chat", c => RateLimitPartition.GetFixedWindowLimiter(Ip(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});

// ---------- Health ----------
builder.Services.AddHealthChecks().AddCheck<DbHealthCheck>("db");

// ---------- Сервисы ----------
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<Gamification>();
builder.Services.AddScoped<HelpService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddSingleton<IPaymentProvider>(_ => (cfg["PAYMENT_PROVIDER"] ?? "mock") switch
{
    // "freedompay" => new FreedomPayProvider(...), "kaspi" => ..., "stripe" => ...
    _ => new MockPaymentProvider()
});
builder.Services.AddHostedService<Background>();
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

// ---------- Авто-миграция + импорт старых JSON + админы из env ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    db.Database.Migrate();
    db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
    LegacyImport.Run(db, cfg["USERS_FILE"] ?? "users.json", cfg["DATA_FILE"] ?? "requests.json", app.Logger);

    string[] admins = (cfg["ADMIN_NAMES"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    foreach (var u in db.Users.Where(u => u.IsAdmin || admins.Contains(u.Name)).ToList())
        u.IsAdmin = admins.Contains(u.Name, StringComparer.OrdinalIgnoreCase);
    db.SaveChanges();
}

if ((cfg["PAYMENT_PROVIDER"] ?? "mock") == "mock") app.Logger.LogWarning("PAYMENT_PROVIDER=mock: реальные деньги не принимаются");

app.UseForwardedHeaders();
app.UseExceptionHandler(e => e.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    app.Logger.LogError(ex, "Unhandled");
    ctx.Response.StatusCode = ex is BadHttpRequestException ? 400 : 500;
    await ctx.Response.WriteAsJsonAsync(ctx.Response.StatusCode == 400 ? "Некорректный запрос" : "Ошибка сервера");
}));
if (prod) app.UseHsts();

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["X-Frame-Options"] = "DENY";
    h["Permissions-Policy"] = "geolocation=(), camera=(), microphone=()";
    h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; connect-src 'self'; frame-ancestors 'none'";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        string p = c.File.Name;
        c.Context.Response.Headers.CacheControl = p is "sw.js" or "index.html" or "manifest.webmanifest" ? "no-cache" : "public, max-age=3600";
    }
});
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");

// Digital Asset Links для TWA (Google Play): значения берутся из env.
app.MapGet("/.well-known/assetlinks.json", (IConfiguration c) =>
{
    string pkg = c["ANDROID_PACKAGE"] ?? "kz.komek.app";
    string[] fps = (c["ANDROID_SHA256"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    return Results.Json(new[]
    {
        new
        {
            relation = new[] { "delegate_permission/common.handle_all_urls" },
            target = new { @namespace = "android_app", package_name = pkg, sha256_cert_fingerprints = fps }
        }
    });
});

app.MapApi();

app.Run();

class DbHealthCheck(AppDb db) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct)
            ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy()
            : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("db");
}
