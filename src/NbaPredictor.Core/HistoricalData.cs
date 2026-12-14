namespace NbaPredictor.Core;

public sealed record Game(string GameId, DateOnly Date, int Season, string Home, string Away, int HomePts, int AwayPts);

/// <summary>Downloads and caches historical games and per-player stats as CSV in data/.</summary>
public static class HistoricalData
{
    static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(800);   // be polite to stats.nba.com

    public static async Task<List<Game>> FetchSeasonAsync(StatsNbaClient c, int season, CancellationToken ct = default)
    {
        var log = await c.LeagueGameLog(season, ct);
        var byGame = log.Where(r => r.Str("WL") != "").GroupBy(r => r.Str("GAME_ID"));
        var games = new List<Game>();
        foreach (var g in byGame)
        {
            var home = g.FirstOrDefault(r => r.Str("MATCHUP").Contains(" vs. "));
            var away = g.FirstOrDefault(r => r.Str("MATCHUP").Contains(" @ "));
            if (home is null || away is null) continue;
            games.Add(new Game(g.Key, DateOnly.Parse(home.Str("GAME_DATE")[..10]), season,
                home.Str("TEAM_ABBREVIATION"), away.Str("TEAM_ABBREVIATION"),
                (int)home.Num("PTS"), (int)away.Num("PTS")));
        }
        return games.OrderBy(x => x.Date).ThenBy(x => x.GameId).ToList();
    }

    public static async Task FetchGamesAsync(IEnumerable<int> seasons, Action<string> log, CancellationToken ct = default)
    {
        using var c = new StatsNbaClient();
        var want = seasons.ToHashSet();
        var all = File.Exists(Settings.GamesCsv) ? LoadGames().Where(g => !want.Contains(g.Season)).ToList() : [];
        foreach (var s in want.Order())
        {
            var games = await FetchSeasonAsync(c, s, ct);
            log($"  {Settings.SeasonStr(s)}: {games.Count} games");
            all.AddRange(games);
            await Task.Delay(Pause, ct);
        }
        SaveGames(all);
    }

    public static void SaveGames(IEnumerable<Game> games) =>
        Csv.Write(Settings.GamesCsv, ["game_id", "date", "season", "home", "away", "home_pts", "away_pts"],
            games.OrderBy(g => g.Date).ThenBy(g => g.GameId)
               .Select(g => new object[] { g.GameId, g.Date.ToString("yyyy-MM-dd"), g.Season, g.Home, g.Away, g.HomePts, g.AwayPts }));

    public static List<Game> LoadGames() =>
        Csv.Read(Settings.GamesCsv).Select(r => new Game(r["game_id"], DateOnly.Parse(r["date"]), (int)r.D("season"),
            r["home"], r["away"], (int)r.D("home_pts"), (int)r.D("away_pts")))
           .OrderBy(g => g.Date).ThenBy(g => g.GameId).ToList();

    /// <summary>Per player: team, GP, MPG, PIE and minutes-weighted on/off net rating.</summary>
    public static async Task FetchPlayersAsync(int season, Action<string> log, CancellationToken ct = default)
    {
        using var c = new StatsNbaClient();
        var adv = await c.PlayerAdvanced(season, ct);
        var teamIds = (await c.LeagueGameLog(Math.Min(season, Settings.CurrentSeason), ct))
            .Select(r => (int)r.Num("TEAM_ID")).Distinct().ToList();

        var onoff = new Dictionary<int, (double Min, double Weighted)>();
        foreach (var t in teamIds)
        {
            await Task.Delay(Pause, ct);
            var (on, off) = await c.OnOff(t, season, ct);
            var offBy = off.ToDictionary(r => (int)r.Num("VS_PLAYER_ID"));
            foreach (var r in on)
            {
                var id = (int)r.Num("VS_PLAYER_ID");
                if (!offBy.TryGetValue(id, out var o)) continue;
                var min = r.Num("MIN");
                var diff = r.Num("NET_RATING") - o.Num("NET_RATING");
                var prev = onoff.GetValueOrDefault(id);
                onoff[id] = (prev.Min + min, prev.Weighted + diff * min);   // traded players: weight by minutes
            }
        }
        Csv.Write(Settings.PlayersCsv(season), ["player_id", "name", "team", "gp", "mpg", "pie", "on_min", "onoff"],
            adv.Select(r =>
            {
                var id = (int)r.Num("PLAYER_ID");
                var (min, w) = onoff.GetValueOrDefault(id);
                return new object[] { id, r.Str("PLAYER_NAME"), r.Str("TEAM_ABBREVIATION"), r.Num("GP"), r.Num("MIN"),
                    r.Num("PIE"), min, min > 0 ? Math.Round(w / min, 2) : 0 };
            }));
        log($"  players {Settings.SeasonStr(season)}: {adv.Count} (on/off for {onoff.Count})");
    }
}
