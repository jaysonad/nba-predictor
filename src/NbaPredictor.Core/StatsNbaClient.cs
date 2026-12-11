using System.Net;
using System.Text.Json;

namespace NbaPredictor.Core;

/// <summary>Thin client for stats.nba.com (the same JSON the nba.com stats pages use).</summary>
public sealed class StatsNbaClient : IDisposable
{
    readonly HttpClient _http;

    public StatsNbaClient()
    {
        _http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            BaseAddress = new Uri("https://stats.nba.com/stats/"),
            Timeout = TimeSpan.FromSeconds(30),
        };
        // stats.nba.com silently stalls requests that don't carry the headers its own site sends
        // (same set the open-source nba_api package uses)
        var h = _http.DefaultRequestHeaders;
        h.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/145.0.0.0 Safari/537.36");
        h.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        h.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.5");
        h.TryAddWithoutValidation("Referer", "https://www.nba.com/");
        h.TryAddWithoutValidation("Pragma", "no-cache");
        h.TryAddWithoutValidation("Cache-Control", "no-cache");
        h.TryAddWithoutValidation("Sec-Ch-Ua", "\"Not:A-Brand\";v=\"99\", \"Google Chrome\";v=\"145\", \"Chromium\";v=\"145\"");
        h.TryAddWithoutValidation("Sec-Ch-Ua-Mobile", "?0");
        h.TryAddWithoutValidation("Sec-Fetch-Dest", "empty");
    }

    public async Task<List<Dictionary<string, JsonElement>>> GetAsync(
        string endpoint, IDictionary<string, string> query, int resultSet = 0, CancellationToken ct = default) =>
        (await GetSetsAsync(endpoint, query, ct))[resultSet];

    public async Task<List<List<Dictionary<string, JsonElement>>>> GetSetsAsync(
        string endpoint, IDictionary<string, string> query, CancellationToken ct = default)
    {
        var qs = string.Join('&', query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var resp = await _http.GetAsync($"{endpoint}?{qs}", ct);
                resp.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStreamAsync(ct));
                return doc.RootElement.GetProperty("resultSets").EnumerateArray().Select(set =>
                {
                    var headers = set.GetProperty("headers").EnumerateArray().Select(x => x.GetString()!).ToArray();
                    return set.GetProperty("rowSet").EnumerateArray().Select(row =>
                    {
                        var d = new Dictionary<string, JsonElement>();
                        var i = 0;
                        foreach (var v in row.EnumerateArray()) d[headers[i++]] = v.Clone();
                        return d;
                    }).ToList();
                }).ToList();
            }
            catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested)
            {
                await Task.Delay(3000 * attempt, ct);
            }
        }
    }

    public void Dispose() => _http.Dispose();

    // ---- endpoints used by the project ----

    public Task<List<Dictionary<string, JsonElement>>> LeagueGameLog(int season, CancellationToken ct = default) =>
        GetAsync("leaguegamelog", new Dictionary<string, string>
        {
            ["Counter"] = "1000", ["Direction"] = "ASC", ["LeagueID"] = "00", ["PlayerOrTeam"] = "T",
            ["Season"] = Settings.SeasonStr(season), ["SeasonType"] = "Regular Season", ["Sorter"] = "DATE",
            ["DateFrom"] = "", ["DateTo"] = "",
        }, 0, ct);

    static Dictionary<string, string> DashParams(int season, string perMode) => new()
    {
        ["LastNGames"] = "0", ["MeasureType"] = "Advanced", ["Month"] = "0", ["OpponentTeamID"] = "0",
        ["PaceAdjust"] = "N", ["PerMode"] = perMode, ["Period"] = "0", ["PlusMinus"] = "N", ["Rank"] = "N",
        ["Season"] = Settings.SeasonStr(season), ["SeasonType"] = "Regular Season", ["LeagueID"] = "00",
        ["DateFrom"] = "", ["DateTo"] = "", ["GameSegment"] = "", ["Location"] = "", ["Outcome"] = "",
        ["SeasonSegment"] = "", ["VsConference"] = "", ["VsDivision"] = "",
    };

    public Task<List<Dictionary<string, JsonElement>>> PlayerAdvanced(int season, CancellationToken ct = default)
    {
        var p = DashParams(season, "PerGame");
        foreach (var k in new[] { "College", "Conference", "Country", "Division", "DraftPick", "DraftYear", "GameScope",
                     "Height", "PORound", "PlayerExperience", "PlayerPosition", "ShotClockRange", "StarterBench",
                     "TeamID", "TwoWay", "Weight" })
            p[k] = k is "PORound" or "TeamID" ? "0" : "";
        return GetAsync("leaguedashplayerstats", p, 0, ct);
    }

    /// <summary>Returns (on court rows, off court rows) for every player on a team.</summary>
    public async Task<(List<Dictionary<string, JsonElement>> On, List<Dictionary<string, JsonElement>> Off)> OnOff(
        int teamId, int season, CancellationToken ct = default)
    {
        var p = DashParams(season, "Totals");
        p["TeamID"] = teamId.ToString();
        var sets = await GetSetsAsync("teamplayeronoffsummary", p, ct);
        return (sets[1], sets[2]);
    }
}

public static class JsonRow
{
    public static double Num(this Dictionary<string, JsonElement> r, string k) =>
        r.TryGetValue(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    public static string Str(this Dictionary<string, JsonElement> r, string k) =>
        r.TryGetValue(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" :
        r.TryGetValue(k, out v) ? v.ToString() : "";
}
