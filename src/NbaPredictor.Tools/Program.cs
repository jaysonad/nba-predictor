using NbaPredictor.Core;

// dotnet run --project src/NbaPredictor.Tools -- <command>
//   fetch [--refresh]   download games + player stats (refresh = current season only)
//   train               build Elo + logistic model, print held-out accuracy
//   impact              rebuild player impact table
//   inject "Name" out   push a manual injury item into the live database (demo / testing)

var cmd = args.FirstOrDefault() ?? "help";
void Log(string s) => Console.WriteLine(s);

switch (cmd)
{
    case "fetch":
        var refresh = args.Contains("--refresh");
        int[] seasons = refresh ? [Settings.CurrentSeason]
            : Enumerable.Range(Settings.FirstSeason, Settings.CurrentSeason - Settings.FirstSeason + 1).ToArray();
        Log("Games:");
        await HistoricalData.FetchGamesAsync(seasons, Log);
        Log("Players:");
        await HistoricalData.FetchPlayersAsync(Settings.CurrentSeason, Log);
        if (!refresh || !File.Exists(Settings.PlayersCsv(Settings.CurrentSeason - 1)))
            await HistoricalData.FetchPlayersAsync(Settings.CurrentSeason - 1, Log);
        Log("Done. Next: train");
        break;

    case "train":
        Log(System.Text.Json.JsonSerializer.Serialize(Trainer.Build(), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        break;

    case "impact":
        var top = PlayerImpact.Build().Take(15);
        Log("Biggest Elo drop if ruled out:");
        foreach (var p in top) Log($"  {p.Name,-26} {p.Team}  {p.Mpg,4} mpg  {p.Points,5:0.0} pts  x{p.PlayedShare:0.00} played  = {p.EloShift,5:0.0} Elo");
        break;

    case "inject" when args.Length >= 3:
        // Goes through the running API so the live engine recomputes and the dashboard updates.
        using (var http = new HttpClient { BaseAddress = new Uri(Environment.GetEnvironmentVariable("API_URL") ?? "http://localhost:5080/") })
        {
            var resp = await http.PostAsync("api/dev/inject", System.Net.Http.Json.JsonContent.Create(new { player = args[1], status = args[2].ToLowerInvariant() }));
            Log($"{(int)resp.StatusCode} {await resp.Content.ReadAsStringAsync()}");
        }
        break;

    case "report" when args.Length >= 2:
        // Parse a downloaded official injury report PDF and print what we read from it.
        var parsed = NbaPredictor.Core.Injuries.NbaReportSource.Parse(File.ReadAllBytes(args[1]), DateTimeOffset.Now);
        foreach (var it in parsed) Log($"  {it.PlayerName,-26} {it.Status,-12} {it.Text}");
        Log($"{parsed.Count} rows");
        break;

    case "nightly":
        // Same refresh the hosted API runs every morning: new ESPN finals -> refit model.
        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
            await NbaPredictor.Core.Live.NightlyRefresh.RunAsync(http, Log, CancellationToken.None);
        break;

    default:
        Log("commands: fetch [--refresh] | train | impact | inject \"Player Name\" <out|doubtful|questionable|probable|available>");
        break;
}
