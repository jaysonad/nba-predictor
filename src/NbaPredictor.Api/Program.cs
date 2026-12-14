using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using NbaPredictor.Api;
using NbaPredictor.Core;
using NbaPredictor.Core.Injuries;
using NbaPredictor.Core.Live;

EnvFile.Load();
Settings.SeedDataDir();
var builder = WebApplication.CreateBuilder(args);
// Local tool: listen on loopback only. Host filtering (appsettings AllowedHosts) blocks DNS-rebinding.
builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("API_URLS") ?? "http://127.0.0.1:5080");
builder.Services.AddHttpClient("feeds", c =>
{
    c.Timeout = TimeSpan.FromSeconds(30);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("nba-predictor/1.0 (+learning project)");
});
builder.Services.AddSingleton(_ => new LiveEngine(Settings.DbPath));
builder.Services.AddSingleton<Broadcaster>();
builder.Services.AddSingleton<IEnumerable<IInjurySource>>(sp =>
{
    var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient("feeds");
    var engine = sp.GetRequiredService<LiveEngine>();
    return [new EspnSource(http), new NbaReportSource(http), new XSource(http, () => engine.Roster)];
});
builder.Services.AddHostedService<Poller>();
// Browsers may only call this API from the origins listed in CORS_ORIGINS (e.g. the Vercel site). GET only, no cookies.
var origins = (Environment.GetEnvironmentVariable("CORS_ORIGINS") ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Where(o => Uri.TryCreate(o, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.AbsolutePath == "/")
    .Select(o => o.TrimEnd('/')).ToArray();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).WithMethods("GET").WithHeaders("Accept")));

// Rate limits per client IP. Behind a proxy, CLIENT_IP_HEADER names the header the proxy itself sets
// (Fly.io: Fly-Client-IP), so a caller can't dodge limits by sending a fake X-Forwarded-For.
var ipHeader = Environment.GetEnvironmentVariable("CLIENT_IP_HEADER");
string ClientIp(HttpContext c) =>
    (ipHeader is { Length: > 0 } && c.Request.Headers.TryGetValue(ipHeader, out var v) && IPAddress.TryParse(v.ToString(), out var ip)
        ? ip : c.Connection.RemoteIpAddress)?.ToString() ?? "unknown";
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("api", c => RateLimitPartition.GetFixedWindowLimiter(ClientIp(c),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("stream", c => RateLimitPartition.GetConcurrencyLimiter(ClientIp(c),
        _ => new ConcurrencyLimiterOptions { PermitLimit = 3, QueueLimit = 0 }));
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ => RateLimitPartition.GetConcurrencyLimiter("all",
        _ => new ConcurrencyLimiterOptions { PermitLimit = 300, QueueLimit = 0 }));
});

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);

var app = builder.Build();

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; connect-src 'self'; frame-ancestors 'none'";
    if (ctx.Request.IsHttps || ctx.Request.Headers["X-Forwarded-Proto"] == "https")
        h["Strict-Transport-Security"] = "max-age=31536000";
    await next();
});
app.UseCors();
app.UseRateLimiter();

// Built React app (npm run build in web/) is served from here; in development Vite serves it instead.
var dist = Path.Combine(Path.GetDirectoryName(Settings.DataDir)!, "web", "dist");
if (Directory.Exists(dist))
{
    var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(dist);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
}

var engine = app.Services.GetRequiredService<LiveEngine>();
var bus = app.Services.GetRequiredService<Broadcaster>();
engine.Changed += bus.Publish;

app.MapGet("/healthz", () => Results.Text("ok"));
app.MapGet("/api/state", () => Results.Json(engine.Snapshot())).RequireRateLimiting("api");
app.MapGet("/api/metrics", () => Results.Text(Trainer.MetricsText(), "application/json")).RequireRateLimiting("api");
app.MapGet("/api/players", () => Results.Json(engine.Roster.All.OrderByDescending(p => p.EloShift).Take(60))).RequireRateLimiting("api");

// Server-sent events: the page refetches /api/state the instant anything changes.
app.MapGet("/api/stream", async (HttpContext ctx, CancellationToken ct) =>
{
    ctx.Response.Headers.ContentType = "text/event-stream";
    ctx.Response.Headers.CacheControl = "no-store";
    var reader = bus.Subscribe(out var id);
    try
    {
        await ctx.Response.WriteAsync("event: hello\ndata: {}\n\n", ct);
        await ctx.Response.Body.FlushAsync(ct);
        while (!ct.IsCancellationRequested)
        {
            using var beat = CancellationTokenSource.CreateLinkedTokenSource(ct);
            beat.CancelAfter(TimeSpan.FromSeconds(20));
            try { await reader.ReadAsync(beat.Token); await ctx.Response.WriteAsync("event: changed\ndata: {}\n\n", ct); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { await ctx.Response.WriteAsync(": ping\n\n", ct); }
            await ctx.Response.Body.FlushAsync(ct);
        }
    }
    catch (OperationCanceledException) { }
    finally { bus.Unsubscribe(id); }
}).RequireRateLimiting("stream");

// Manual news item, for demos and tests. Development only, and only from this machine.
app.MapPost("/api/dev/inject", (InjectRequest req, HttpContext ctx) =>
{
    if (!app.Environment.IsDevelopment() && Environment.GetEnvironmentVariable("ALLOW_INJECT") != "1") return Results.NotFound();
    if (ctx.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip)) return Results.StatusCode(403);
    var status = (req.Status ?? "").Trim().ToLowerInvariant();
    if (!Settings.PlayProb.ContainsKey(status) || string.IsNullOrWhiteSpace(req.Player) || req.Player.Length > 60)
        return Results.BadRequest(new { error = "player (max 60 chars) and status (out|doubtful|questionable|probable|available) required" });
    var player = engine.Roster.Match(req.Player);
    if (player is null) return Results.NotFound(new { error = "player not found on a current roster" });
    var seen = DateTimeOffset.UtcNow;
    var sw = Stopwatch.StartNew();
    var changed = engine.Ingest([new InjuryItem("manual", player.Name, status, seen, $"Manual test: {player.Name} {status}", player.Team)], seen);
    return Results.Json(new { player = player.Name, player.Team, status, changed, ms = sw.Elapsed.TotalMilliseconds });
});

app.Run();

record InjectRequest(string? Player, string? Status);
