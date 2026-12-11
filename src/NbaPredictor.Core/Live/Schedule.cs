using System.Text.Json;
using NbaPredictor.Core.Injuries;

namespace NbaPredictor.Core.Live;

public sealed record ScheduledGame(string Id, DateOnly Day, DateTimeOffset Start, string Home, string Away,
    string State, int HomeScore, int AwayScore, string Detail);

/// <summary>Today's slate from ESPN's public scoreboard (free, no key).</summary>
public static class Schedule
{
    public static async Task<List<ScheduledGame>> TodayAsync(HttpClient http, DateOnly day, CancellationToken ct)
    {
        var url = $"https://site.api.espn.com/apis/site/v2/sports/basketball/nba/scoreboard?dates={day:yyyyMMdd}";
        using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
        var games = new List<ScheduledGame>();
        foreach (var e in doc.RootElement.GetProperty("events").EnumerateArray())
        {
            var comp = e.GetProperty("competitions")[0];
            string home = "", away = "";
            int hs = 0, @as = 0;
            foreach (var c in comp.GetProperty("competitors").EnumerateArray())
            {
                var abbr = c.GetProperty("team").GetProperty("abbreviation").GetString() ?? "";
                abbr = EspnSource.ToNba.GetValueOrDefault(abbr, abbr);
                int.TryParse(c.TryGetProperty("score", out var s) ? s.GetString() : "0", out var score);
                if (c.GetProperty("homeAway").GetString() == "home") { home = abbr; hs = score; } else { away = abbr; @as = score; }
            }
            var type = e.GetProperty("status").GetProperty("type");
            games.Add(new ScheduledGame(Settings.CleanText(e.GetProperty("id").GetString(), 20), day,
                DateTimeOffset.Parse(e.GetProperty("date").GetString()!), home, away,
                type.GetProperty("state").GetString() ?? "pre", hs, @as,
                Settings.CleanText(type.TryGetProperty("shortDetail", out var sd) ? sd.GetString() : "", 40)));
        }
        return games.OrderBy(g => g.Start).ToList();
    }
}
