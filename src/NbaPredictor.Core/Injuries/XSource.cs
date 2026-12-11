using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace NbaPredictor.Core.Injuries;

/// <summary>
/// X (Twitter) API v2 adapter: watches trusted NBA injury reporters through the official API, never by scraping.
/// Off unless X_BEARER_TOKEN is set. Two modes (X_MODE):
///   search  polls GET /2/tweets/search/recent with since_id (cheapest, ~X_POLL_SECONDS delay)
///   stream  holds GET /2/tweets/search/stream open: posts arrive in about a second (needs a tier that allows it)
/// </summary>
public sealed partial class XSource : IInjurySource
{
    const string Api = "https://api.x.com/2/";
    const string RuleTag = "nba-injury-reporters";

    readonly HttpClient _http;
    readonly Func<Roster> _roster;
    readonly string? _token = Environment.GetEnvironmentVariable("X_BEARER_TOKEN");
    readonly string _mode = (Environment.GetEnvironmentVariable("X_MODE") ?? "search").Trim().ToLowerInvariant();
    readonly string[] _accounts;
    readonly Channel<InjuryItem> _streamed = Channel.CreateBounded<InjuryItem>(500);
    Task? _streamTask;
    string? _sinceId;

    public XSource(HttpClient http, Func<Roster> roster)
    {
        _http = http;
        _roster = roster;
        // handles go into a query string: allow only valid X handles so nothing can be injected
        _accounts = (Environment.GetEnvironmentVariable("X_ACCOUNTS") ?? "ShamsCharania,ChrisBHaynes,Underdog__NBA")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(a => HandleRe().IsMatch(a)).Distinct().Take(20).ToArray();
        Interval = _mode == "stream" ? TimeSpan.FromSeconds(1)
            : TimeSpan.FromSeconds(Math.Max(15, int.TryParse(Environment.GetEnvironmentVariable("X_POLL_SECONDS"), out var s) ? s : 60));
    }

    public string Name => "x";
    public TimeSpan Interval { get; }
    public bool Enabled => !string.IsNullOrWhiteSpace(_token) && _accounts.Length > 0;
    public string Query => "(" + string.Join(" OR ", _accounts.Select(a => "from:" + a)) + ") -is:retweet -is:reply";

    HttpRequestMessage Req(HttpMethod m, string path)
    {
        var r = new HttpRequestMessage(m, Api + path);
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return r;
    }

    public async Task<IReadOnlyList<InjuryItem>> FetchAsync(CancellationToken ct)
    {
        if (!Enabled) return [];
        if (_mode == "stream")
        {
            _streamTask ??= Task.Run(() => StreamLoopAsync(ct), ct);
            var list = new List<InjuryItem>();
            while (_streamed.Reader.TryRead(out var it)) list.Add(it);
            return list;
        }

        var path = "tweets/search/recent?max_results=50&tweet.fields=created_at&expansions=author_id&user.fields=username&query="
                   + Uri.EscapeDataString(Query) + (_sinceId is null ? "" : "&since_id=" + Uri.EscapeDataString(_sinceId));
        using var resp = await _http.SendAsync(Req(HttpMethod.Get, path), ct);
        if ((int)resp.StatusCode == 429) return [];                       // rate limited: try next interval
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        if (root.TryGetProperty("meta", out var meta) && meta.TryGetProperty("newest_id", out var newest))
            _sinceId = newest.GetString();
        var users = Users(root);
        var items = new List<InjuryItem>();
        if (root.TryGetProperty("data", out var data))
            foreach (var t in data.EnumerateArray()) items.AddRange(FromTweet(t, users));
        return items;
    }

    static Dictionary<string, string> Users(JsonElement root) =>
        root.TryGetProperty("includes", out var inc) && inc.TryGetProperty("users", out var us)
            ? us.EnumerateArray().ToDictionary(u => u.GetProperty("id").GetString()!, u => u.GetProperty("username").GetString()!)
            : [];

    IEnumerable<InjuryItem> FromTweet(JsonElement t, Dictionary<string, string> users)
    {
        var id = t.GetProperty("id").GetString() ?? "";
        var text = Settings.CleanText(t.GetProperty("text").GetString());
        var when = t.TryGetProperty("created_at", out var c) && DateTimeOffset.TryParse(c.GetString(), out var dt) ? dt : DateTimeOffset.UtcNow;
        var user = t.TryGetProperty("author_id", out var a) ? users.GetValueOrDefault(a.GetString() ?? "", "x") : "x";
        var url = IdRe().IsMatch(id) && HandleRe().IsMatch(user) ? $"https://x.com/{user}/status/{id}" : null;
        return ParseTweet(_roster(), text, when, url, "@" + user);
    }

    /// <summary>One item per player named in the post; each gets the status nearest after his name.</summary>
    public static List<InjuryItem> ParseTweet(Roster roster, string text, DateTimeOffset when, string? url = null, string by = "")
    {
        var hits = roster.FindInText(text);
        var norm = " " + Settings.NormName(text.Replace(",", " ")) + " ";
        var items = new List<InjuryItem>();
        for (var i = 0; i < hits.Count; i++)
        {
            var end = i + 1 < hits.Count ? hits[i + 1].Pos : norm.Length;
            var status = StatusParser.Parse(norm[hits[i].Pos..end]) ?? (hits.Count == 1 ? StatusParser.Parse(text) : null);
            if (status is not null)
                items.Add(new InjuryItem("x", hits[i].Player.Name, status, when, $"{by}: {text}".Trim(), hits[i].Player.Team, url));
        }
        return items;
    }

    async Task StreamLoopAsync(CancellationToken ct)
    {
        var backoff = TimeSpan.FromSeconds(5);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await EnsureRuleAsync(ct);
                using var req = Req(HttpMethod.Get, "tweets/search/stream?tweet.fields=created_at&expansions=author_id&user.fields=username");
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                backoff = TimeSpan.FromSeconds(5);
                using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(ct));
                while (!ct.IsCancellationRequested && await reader.ReadLineAsync(ct) is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line) || line.Length > 100_000) continue;   // keep-alive / junk
                    using var doc = JsonDocument.Parse(line);
                    if (!doc.RootElement.TryGetProperty("data", out var t)) continue;
                    foreach (var it in FromTweet(t, Users(doc.RootElement))) _streamed.Writer.TryWrite(it);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception)
            {
                await Task.Delay(backoff, ct);
                backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, 300));
            }
        }
    }

    async Task EnsureRuleAsync(CancellationToken ct)
    {
        using var get = await _http.SendAsync(Req(HttpMethod.Get, "tweets/search/stream/rules"), ct);
        get.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await get.Content.ReadAsStringAsync(ct));
        var ours = doc.RootElement.TryGetProperty("data", out var d)
            ? d.EnumerateArray().Where(r => r.TryGetProperty("tag", out var tg) && tg.GetString() == RuleTag).ToList() : [];
        if (ours.Any(r => r.GetProperty("value").GetString() == Query)) return;
        if (ours.Count > 0)
        {
            using var del = Req(HttpMethod.Post, "tweets/search/stream/rules");
            del.Content = JsonContent.Create(new { delete = new { ids = ours.Select(r => r.GetProperty("id").GetString()).ToArray() } });
            (await _http.SendAsync(del, ct)).Dispose();
        }
        using var add = Req(HttpMethod.Post, "tweets/search/stream/rules");
        add.Content = JsonContent.Create(new { add = new[] { new { value = Query, tag = RuleTag } } });
        using var res = await _http.SendAsync(add, ct);
        res.EnsureSuccessStatusCode();
    }

    [GeneratedRegex(@"^[A-Za-z0-9_]{1,15}$")] private static partial Regex HandleRe();
    [GeneratedRegex(@"^[0-9]{1,25}$")] private static partial Regex IdRe();
}
