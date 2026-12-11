using System.Text.Json;

namespace NbaPredictor.Core.Injuries;

/// <summary>ESPN's public injury feed. Free, no key. A player dropping off the list counts as cleared.</summary>
public sealed class EspnSource(HttpClient http) : IInjurySource
{
    const string Url = "https://site.api.espn.com/apis/site/v2/sports/basketball/nba/injuries";

    public static readonly IReadOnlyDictionary<string, string> ToNba = new Dictionary<string, string>
    {
        ["GS"] = "GSW", ["NY"] = "NYK", ["SA"] = "SAS", ["NO"] = "NOP", ["UTAH"] = "UTA", ["WSH"] = "WAS", ["PHO"] = "PHX",
    };

    static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["out"] = "out", ["doubtful"] = "doubtful", ["questionable"] = "questionable",
        ["day-to-day"] = "questionable", ["probable"] = "probable", ["active"] = "available",
    };

    Dictionary<string, InjuryItem>? _last;

    public string Name => "espn";
    public TimeSpan Interval => TimeSpan.FromSeconds(60);
    public bool Enabled => true;

    public async Task<IReadOnlyList<InjuryItem>> FetchAsync(CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await http.GetStringAsync(Url, ct));
        var current = new Dictionary<string, InjuryItem>();
        foreach (var team in doc.RootElement.GetProperty("injuries").EnumerateArray())
        foreach (var inj in team.GetProperty("injuries").EnumerateArray())
        {
            if (!inj.TryGetProperty("athlete", out var ath)) continue;
            var name = ath.TryGetProperty("displayName", out var n) ? n.GetString() : null;
            var raw = inj.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
            var blurb = Settings.CleanText(inj.TryGetProperty("shortComment", out var c) ? c.GetString() : "");
            var status = Map.GetValueOrDefault(raw.Trim()) ?? StatusParser.Parse(blurb);
            if (string.IsNullOrWhiteSpace(name) || status is null) continue;
            string? abbr = ath.TryGetProperty("team", out var t) && t.TryGetProperty("abbreviation", out var a) ? a.GetString() : null;
            var when = inj.TryGetProperty("date", out var d) && DateTimeOffset.TryParse(d.GetString(), out var dt) ? dt : DateTimeOffset.UtcNow;
            current[name] = new InjuryItem(Name, name, status, when, blurb, abbr is null ? null : ToNba.GetValueOrDefault(abbr, abbr));
        }

        var items = current.Values.ToList();
        if (_last is not null)
            items.AddRange(_last.Where(kv => !current.ContainsKey(kv.Key)).Select(kv =>
                new InjuryItem(Name, kv.Key, "available", DateTimeOffset.UtcNow, "Removed from ESPN injury list", kv.Value.Team)));
        _last = current;
        return items;
    }
}
