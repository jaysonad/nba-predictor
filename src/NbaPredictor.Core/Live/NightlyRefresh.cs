namespace NbaPredictor.Core.Live;

/// <summary>
/// Keeps a hosted instance current without anyone's laptop: adds last night's final scores
/// (from ESPN, which answers cloud servers) to games.csv and re-runs Elo + the logistic fit.
/// Player stats come from stats.nba.com, which often blocks data-centre IPs, so that part is best effort.
/// </summary>
public static class NightlyRefresh
{
    public static async Task<string> RunAsync(HttpClient http, Action<string> log, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(Settings.TodayEastern());
        var games = HistoricalData.LoadGames();
        var seen = games.Select(g => (g.Date, g.Home, g.Away)).ToHashSet();
        var added = 0;
        for (var back = 3; back >= 1; back--)
        {
            var day = today.AddDays(-back);
            foreach (var g in await Schedule.TodayAsync(http, day, ct))
            {
                if (g.State != "post" || g.HomeScore == g.AwayScore || !seen.Add((day, g.Home, g.Away))) continue;
                games.Add(new Game("E" + g.Id, day, Settings.SeasonOf(day), g.Home, g.Away, g.HomeScore, g.AwayScore));
                added++;
            }
        }
        if (added > 0)
        {
            HistoricalData.SaveGames(games);
            Trainer.Build();
        }

        var players = "skipped";
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(4));
            await HistoricalData.FetchPlayersAsync(Settings.CurrentSeason, log, cts.Token);
            PlayerImpact.Build();
            players = "updated";
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            players = "unchanged (stats.nba.com unreachable: " + e.GetType().Name + ")";
        }
        var msg = $"nightly refresh: {added} new final(s), players {players}";
        log(msg);
        return msg;
    }
}
