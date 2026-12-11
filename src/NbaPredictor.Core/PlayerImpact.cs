namespace NbaPredictor.Core;

public sealed record Player(int Id, string Name, string Key, string Team, double Mpg, double Per100,
    double Points, double PlayedShare, double EloShift);

/// <summary>
/// How much a team loses when a player sits.
///   per100    = 0.5 * shrunk on/off + 0.5 * box-score (PIE) value over replacement
///   points    = per100 * MPG / 48
///   eloShift  = points * 28 * share of the team's games he has played
/// The last factor avoids double counting: if he has already missed most games,
/// the team's Elo has already absorbed life without him.
/// </summary>
public static class PlayerImpact
{
    const double ShrinkMinutes = 1500, PrevWeight = 0.5, Replacement = -1.5, AvgPie = 0.095;

    public static List<Player> Build()
    {
        var cur = Csv.Read(Settings.PlayersCsv(Settings.CurrentSeason));
        var prevPath = Settings.PlayersCsv(Settings.CurrentSeason - 1);
        var prev = File.Exists(prevPath) ? Csv.Read(prevPath).ToDictionary(r => r["player_id"]) : [];

        var teamGp = HistoricalData.LoadGames().Where(g => g.Season == Settings.CurrentSeason)
            .SelectMany(g => new[] { g.Home, g.Away }).GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());

        var players = new List<Player>();
        foreach (var r in cur)
        {
            var p = prev.GetValueOrDefault(r["player_id"]) ?? [];
            double wCur = r.D("on_min"), wPrev = PrevWeight * p.D("on_min"), tot = wCur + wPrev;
            var raw = tot > 0 ? (r.D("onoff") * wCur + p.D("onoff") * wPrev) / tot : 0;
            var onoff = raw * tot / (tot + ShrinkMinutes);

            double mCur = r.D("gp") * r.D("mpg"), mPrev = PrevWeight * p.D("gp") * p.D("mpg");
            var pie = mCur + mPrev > 0 ? (r.D("pie") * mCur + p.D("pie") * mPrev) / (mCur + mPrev) : 0;
            var box = (pie - AvgPie) * 60 - Replacement;

            var per100 = Math.Clamp(0.5 * onoff + 0.5 * box, 0, 10);
            var gp = r.D("gp");
            var mpg = gp >= 3 ? r.D("mpg") : Math.Max(r.D("mpg"), p.D("mpg"));
            var points = per100 * mpg / 48;
            var share = gp >= 3
                ? Math.Clamp(gp / Math.Max(1, teamGp.GetValueOrDefault(r["team"], 1)), 0, 1)
                : Math.Min(p.D("gp") / 82, 1);       // early season / new arrival: last year's availability

            players.Add(new Player((int)r.D("player_id"), r["name"], Settings.NormName(r["name"]), r["team"],
                Math.Round(mpg, 1), Math.Round(per100, 2), Math.Round(points, 2), Math.Round(share, 2),
                Math.Round(points * Settings.EloPerPoint * share, 1)));
        }
        players = players.OrderByDescending(p => p.EloShift).ToList();
        Csv.Write(Settings.ImpactCsv, ["player_id", "name", "key", "team", "mpg", "per100", "points", "played_share", "elo_shift"],
            players.Select(p => new object[] { p.Id, p.Name, p.Key, p.Team, p.Mpg, p.Per100, p.Points, p.PlayedShare, p.EloShift }));
        return players;
    }

    public static List<Player> Load() =>
        Csv.Read(Settings.ImpactCsv).Select(r => new Player((int)r.D("player_id"), r["name"], r["key"], r["team"],
            r.D("mpg"), r.D("per100"), r.D("points"), r.D("played_share"), r.D("elo_shift"))).ToList();
}
