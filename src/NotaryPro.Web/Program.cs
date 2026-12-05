using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using NotaryPro.Application.Exceptions;
using NotaryPro.Application.Workspace;
using NotaryPro.Application.Workspace.Requests;
using SystemClock = NotaryPro.Infrastructure.Clock.SystemClock;
using NotaryPro.Infrastructure.Persistence;
using NotaryPro.Web;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 128 * 1024);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.DictionaryKeyPolicy = null; // Keep exact XAML property/command names.
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
});
// Browser sessions expire on process restart. No unencrypted cookie-signing keys on disk.
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "ComptaOPN.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("unlock", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
            AutoReplenishment = true
        }));
});
builder.Services.AddSingleton<WebDatabaseSession>();
builder.Services.AddSingleton<DesktopWorkspaceSessions>();
builder.Services.AddSingleton<WebBackupDownload>();
builder.Services.AddSingleton(provider => provider.GetRequiredService<WebDatabaseSession>().Database);
builder.Services.AddSingleton<SystemClock>();
builder.Services.AddScoped(provider => new OfficeWorkspaceService(
    new SqliteOfficeFileRepository(provider.GetRequiredService<SqliteOfficeDatabase>()),
    new SqliteCashMovementRepository(provider.GetRequiredService<SqliteOfficeDatabase>()),
    provider.GetRequiredService<SystemClock>()));
builder.Services.AddScoped(provider => new OpnLedgerService(
    new SqliteOpnLedgerRepository(provider.GetRequiredService<SqliteOfficeDatabase>()),
    provider.GetRequiredService<SystemClock>()));
builder.Services.AddScoped(provider => new SdcLedgerService(
    new SqliteSdcLedgerRepository(provider.GetRequiredService<SqliteOfficeDatabase>()),
    provider.GetRequiredService<SystemClock>()));
builder.Services.AddScoped<WebLedger>();

var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    // The preview is embedded in Arena; do not send a blanket iframe restriction.
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'self'";
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-store";
        // JSON + a custom header, no CORS, and same-origin validation protect even login/logout against CSRF.
        if (context.Request.Method is not ("GET" or "HEAD" or "OPTIONS"))
        {
            var origin = context.Request.Headers.Origin.ToString();
            var invalidOrigin = origin.Length > 0 && (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase));
            if (context.Request.Headers["X-ComptaOPN"].ToString() != "1" || invalidOrigin
                || context.Request.Headers["Sec-Fetch-Site"].ToString() == "cross-site")
            {
                context.Response.StatusCode = 403;
                await context.Response.WriteAsJsonAsync(new { message = "Same-origin application requests are required." });
                return;
            }
        }
    }
    try { await next(context); }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
    catch (Exception exception) when (!context.Response.HasStarted)
    {
        var (status, message) = exception switch
        {
            WebLoginException => (401, "تعذر فتح القاعدة. تحقق من عبارة المرور ورمز التهيئة عند الإنشاء وسلامة الملف."),
            DuplicateOfficeFileReferenceException => (409, "مرجع الملف موجود مسبقًا."),
            OfficeFileNotFoundException or KeyNotFoundException => (404, "العنصر المطلوب غير موجود في هذا الحساب."),
            ArgumentException => (400, "تحقق من الحقول المطلوبة والمبلغ والتاريخ وأطوال النصوص."),
            OverflowException => (400, "المبلغ خارج النطاق المسموح."),
            InvalidOperationException => (409, "لا تسمح الحالة الحالية بهذه العملية. حدّث العرض وتحقق من الإثبات والحالة."),
            BadHttpRequestException or JsonException => (400, "صيغة الطلب غير صحيحة."),
            _ => (500, "تعذر إتمام العملية على الخادم. لم يُعلن نجاح الحفظ؛ حدّث العرض للتحقق قبل إعادة المحاولة.")
        };
        if (status == 500) app.Logger.LogError("Web operation failed ({ExceptionType}); sensitive details omitted.", exception.GetType().Name);
        // A download can fail before the first body byte. Never label an error JSON as a verified backup.
        context.Response.ContentLength = null;
        context.Response.ContentType = null;
        context.Response.Headers.Remove("Content-Disposition");
        context.Response.Headers.Remove("X-ComptaOPN-Backup-Sha256");
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new { message });
    }
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/api/health", () => Results.Ok(new { status = "running", backend = "ASP.NET Core", configuredStorage = "SQLCipher-compatible SQLite3MC", scope = "shared-desktop-commands-unverified", parityVerified = false }));
app.MapGet("/api/session", (HttpContext context, WebDatabaseSession session) => Results.Ok(new
{
    authenticated = context.User.Identity?.IsAuthenticated == true,
    requiresSetup = session.RequiresSetup
}));
app.MapPost("/api/session/unlock", async (UnlockRequest request, WebDatabaseSession session, HttpContext context, CancellationToken token) =>
{
    await session.UnlockAsync(request.Passphrase, request.SetupToken, token);
    var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "single-office-reviewer"),
        new Claim(ClaimTypes.Sid, Guid.NewGuid().ToString("N"))],
        CookieAuthenticationDefaults.AuthenticationScheme);
    await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
        new AuthenticationProperties { IsPersistent = false });
    return Results.Ok(new { authenticated = true });
}).RequireRateLimiting("unlock");
app.MapPost("/api/session/logout", async (HttpContext context, DesktopWorkspaceSessions sessions) =>
{
    if (context.User.FindFirstValue(ClaimTypes.Sid) is string browserId) sessions.Remove(browserId);
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.NoContent();
}).RequireAuthorization();

var api = app.MapGroup("/api").RequireAuthorization();
api.MapPost("/backups/download", (HttpContext context, WebBackupDownload backup) => backup.DownloadAsync(context));
api.MapGet("/desktop/state", async (HttpContext context, DesktopWorkspaceSessions sessions, CancellationToken token) =>
    Results.Ok(await sessions.DispatchAsync(BrowserId(context.User), null, token)));
api.MapPost("/desktop/action", async (DesktopAction action, HttpContext context, DesktopWorkspaceSessions sessions, CancellationToken token) =>
    Results.Ok(await sessions.DispatchAsync(BrowserId(context.User), action, token)));

api.MapGet("/workspace", async (OfficeWorkspaceService workspace, WebLedger ledger, CancellationToken token) =>
{
    var files = await workspace.GetFilesAsync(token);
    var opn = await ledger.ReadAsync("OPN", token);
    var sdc = await ledger.ReadAsync("SDC", token);
    return Results.Ok(new { files, opn, sdc });
});
api.MapGet("/files", async (OfficeWorkspaceService workspace, CancellationToken token) =>
    Results.Ok(await workspace.GetFilesAsync(token)));
api.MapPost("/files", async (CreateOfficeFileRequest request, OfficeWorkspaceService workspace, CancellationToken token) =>
{
    var file = await workspace.CreateFileAsync(request, token);
    return Results.Created($"/api/files/{file.Id}", file);
});
api.MapPost("/files/{id:guid}/close", async (Guid id, OfficeWorkspaceService workspace, CancellationToken token) =>
    Results.Ok(await workspace.CloseFileAsync(id, token)));
api.MapPost("/files/{id:guid}/archive", async (Guid id, OfficeWorkspaceService workspace, CancellationToken token) =>
    Results.Ok(await workspace.ArchiveFileAsync(id, token)));
api.MapGet("/ledgers/{account}", async (string account, WebLedger ledger, CancellationToken token) =>
    Results.Ok(await ledger.ReadAsync(account, token)));
api.MapPost("/ledgers/{account}", async (string account, RegisterLedgerRequest request, WebLedger ledger, CancellationToken token) =>
    Results.Ok(await ledger.RegisterAsync(account, request, token)));
api.MapPost("/ledgers/{account}/{id:guid}/post", async (string account, Guid id, PostLedgerRequest request, WebLedger ledger, CancellationToken token) =>
    Results.Ok(await ledger.PostAsync(account, id, request, token)));
// Unknown API paths must never fall back to an HTML success response.
app.MapFallback("/api/{**path}", () => Results.NotFound(new { message = "Unknown API endpoint." }));
app.MapFallbackToFile("index.html");
app.Run();

static string BrowserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Sid)
    ?? throw new InvalidOperationException("Sign in again to create a browser workspace.");

public partial class Program { }
