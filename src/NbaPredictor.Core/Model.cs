using System.Text.Json;

namespace NbaPredictor.Core;

/// <summary>Pre-game features for one historical game.</summary>
public sealed record GameFeatures(Game Game, double EloDiff, int RestDiff, int B2bHome, int B2bAway, double PElo, int HomeWon)
{
    public double[] X => [EloDiff / 100.0, RestDiff, B2bHome, B2bAway];
}

public sealed record Scores(int Games, double LogLoss, double Brier, double Accuracy);

public sealed class ModelFile
{
    public string Built { get; set; } = "";
    public string[] Features { get; set; } = [];
    public double[] Coef { get; set; } = [];
    public double Intercept { get; set; }
    public Dictionary<string, double> Elo { get; set; } = [];
    public Dictionary<string, string> LastPlayed { get; set; } = [];
    public string GamesThrough { get; set; } = "";
}

/// <summary>FiveThirtyEight-style Elo with margin-of-victory multiplier and offseason regression.</summary>
public static class Elo
{
    public const int MaxRest = 4;

    public static double Prob(double diff) => 1.0 / (1.0 + Math.Pow(10, -diff / 400.0));

    public static (List<GameFeatures> Features, Dictionary<string, double> Ratings, Dictionary<string, DateOnly> LastPlayed)
        Run(IEnumerable<Game> games)
    {
        var elo = new Dictionary<string, double>();
        var last = new Dictionary<string, DateOnly>();
        var feats = new List<GameFeatures>();
        int? season = null;
        foreach (var g in games)
        {
            if (g.Season != season)
            {
                season = g.Season;
                foreach (var t in elo.Keys.ToList())
                    elo[t] = (1 - Settings.EloRevert) * elo[t] + Settings.EloRevert * Settings.EloMean;
                last.Clear();
            }
            var eh = elo.GetValueOrDefault(g.Home, Settings.EloMean);
            var ea = elo.GetValueOrDefault(g.Away, Settings.EloMean);
            var rh = Rest(last, g.Home, g.Date);
            var ra = Rest(last, g.Away, g.Date);
            var diff = eh + Settings.EloHca - ea;
            var p = Prob(diff);
            var won = g.HomePts > g.AwayPts ? 1 : 0;
            feats.Add(new GameFeatures(g, eh - ea, rh - ra, rh == 1 ? 1 : 0, ra == 1 ? 1 : 0, p, won));

            var mov = Math.Abs(g.HomePts - g.AwayPts);
            var winDiff = won == 1 ? diff : -diff;
            var mult = Math.Pow(mov + 3, 0.8) / (7.5 + 0.006 * winDiff);
            var shift = Settings.EloK * mult * (won - p);
            elo[g.Home] = eh + shift;
            elo[g.Away] = ea - shift;
            last[g.Home] = last[g.Away] = g.Date;
        }
        return (feats, elo, last);
    }

    public static int Rest(IReadOnlyDictionary<string, DateOnly> last, string team, DateOnly day) =>
        last.TryGetValue(team, out var d) ? Math.Clamp(day.DayNumber - d.DayNumber, 0, MaxRest) : MaxRest;
}

/// <summary>L2-regularised logistic regression fit with Newton's method (tiny feature count, so exact and fast).</summary>
public sealed class Logistic
{
    public double[] W { get; private set; } = [];
    public double B { get; private set; }

    public Logistic() { }
    public Logistic(double[] w, double b) { W = w; B = b; }

    public static double Sigmoid(double z) => 1.0 / (1.0 + Math.Exp(-z));

    public double Predict(double[] x)
    {
        var z = B;
        for (var i = 0; i < W.Length; i++) z += W[i] * x[i];
        return Sigmoid(z);
    }

    public Logistic Fit(IReadOnlyList<double[]> xs, IReadOnlyList<int> ys, double l2 = 0.1, int iters = 25)
    {
        var k = xs[0].Length + 1;              // + intercept (last slot, not regularised)
        var beta = new double[k];
        for (var it = 0; it < iters; it++)
        {
            var grad = new double[k];
            var hess = new double[k, k];
            for (var n = 0; n < xs.Count; n++)
            {
                var x = Augment(xs[n]);
                var p = Sigmoid(Dot(beta, x));
                var w = p * (1 - p);
                for (var i = 0; i < k; i++)
                {
                    grad[i] += (p - ys[n]) * x[i];
                    for (var j = 0; j < k; j++) hess[i, j] += w * x[i] * x[j];
                }
            }
            for (var i = 0; i < k - 1; i++) { grad[i] += l2 * beta[i]; hess[i, i] += l2; }
            var step = Solve(hess, grad);
            var max = 0.0;
            for (var i = 0; i < k; i++) { beta[i] -= step[i]; max = Math.Max(max, Math.Abs(step[i])); }
            if (max < 1e-9) break;
        }
        W = beta[..^1];
        B = beta[^1];
        return this;
    }

    static double[] Augment(double[] x) => [.. x, 1.0];
    static double Dot(double[] a, double[] b) { var s = 0.0; for (var i = 0; i < a.Length; i++) s += a[i] * b[i]; return s; }

    /// <summary>Gaussian elimination with partial pivoting.</summary>
    static double[] Solve(double[,] a, double[] b)
    {
        var n = b.Length;
        var m = (double[,])a.Clone();
        var v = (double[])b.Clone();
        for (var c = 0; c < n; c++)
        {
            var piv = c;
            for (var r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[piv, c])) piv = r;
            for (var j = 0; j < n; j++) (m[c, j], m[piv, j]) = (m[piv, j], m[c, j]);
            (v[c], v[piv]) = (v[piv], v[c]);
            for (var r = c + 1; r < n; r++)
            {
                var f = m[r, c] / m[c, c];
                for (var j = c; j < n; j++) m[r, j] -= f * m[c, j];
                v[r] -= f * v[c];
            }
        }
        var x = new double[n];
        for (var r = n - 1; r >= 0; r--)
        {
            var s = v[r];
            for (var j = r + 1; j < n; j++) s -= m[r, j] * x[j];
            x[r] = s / m[r, r];
        }
        return x;
    }
}

public static class Metrics
{
    public static Scores Score(IReadOnlyList<int> y, IReadOnlyList<double> p)
    {
        double ll = 0, br = 0, acc = 0;
        for (var i = 0; i < y.Count; i++)
        {
            var q = Math.Clamp(p[i], 1e-15, 1 - 1e-15);
            ll -= y[i] * Math.Log(q) + (1 - y[i]) * Math.Log(1 - q);
            br += (p[i] - y[i]) * (p[i] - y[i]);
            acc += (p[i] > 0.5 ? 1 : 0) == y[i] ? 1 : 0;
        }
        var n = Math.Max(1, y.Count);
        return new Scores(y.Count, Math.Round(ll / n, 4), Math.Round(br / n, 4), Math.Round(acc / n, 4));
    }
}

/// <summary>Trains the model, scores it on held-out seasons and writes data/model.json + data/metrics.json.</summary>
public static class Trainer
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static object Build()
    {
        var games = HistoricalData.LoadGames();
        var (feats, elo, last) = Elo.Run(games);
        var warm = Settings.FirstSeason + Settings.WarmupSeasons;
        var testMin = Settings.TestSeasons.Min();
        var train = feats.Where(f => f.Game.Season >= warm && f.Game.Season < testMin).ToList();
        var test = feats.Where(f => Settings.TestSeasons.Contains(f.Game.Season)).ToList();

        var lr = new Logistic().Fit(train.Select(f => f.X).ToList(), train.Select(f => f.HomeWon).ToList());
        var y = test.Select(f => f.HomeWon).ToList();
        var homeRate = train.Average(f => f.HomeWon);

        var perSeason = new Dictionary<string, Scores>();
        foreach (var s in Settings.TestSeasons.Append(Settings.CurrentSeason))
        {
            var part = feats.Where(f => f.Game.Season == s).ToList();
            if (part.Count > 0)
                perSeason[Settings.SeasonStr(s)] = Metrics.Score(part.Select(f => f.HomeWon).ToList(), part.Select(f => lr.Predict(f.X)).ToList());
        }
        var metrics = new
        {
            trainSeasons = $"{Settings.SeasonStr(warm)} to {Settings.SeasonStr(testMin - 1)}",
            testSeasons = $"{Settings.SeasonStr(testMin)} to {Settings.SeasonStr(Settings.TestSeasons.Max())}",
            test = new
            {
                alwaysHome = Metrics.Score(y, test.Select(_ => homeRate).ToList()),
                elo = Metrics.Score(y, test.Select(f => f.PElo).ToList()),
                logistic = Metrics.Score(y, test.Select(f => lr.Predict(f.X)).ToList()),
            },
            perSeason,
            coefficients = new { eloDiffPer100 = lr.W[0], restDiff = lr.W[1], b2bHome = lr.W[2], b2bAway = lr.W[3], intercept = lr.B },
        };

        // production fit: every finished season (reported numbers above stay out-of-sample)
        var final = feats.Where(f => f.Game.Season >= warm && f.Game.Season < Settings.CurrentSeason).ToList();
        var prod = new Logistic().Fit(final.Select(f => f.X).ToList(), final.Select(f => f.HomeWon).ToList());
        var model = new ModelFile
        {
            Built = DateTime.UtcNow.ToString("O"),
            Features = ["eloDiff/100", "restDiff", "b2bHome", "b2bAway"],
            Coef = prod.W, Intercept = prod.B,
            Elo = elo.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value, 1)),
            LastPlayed = last.ToDictionary(kv => kv.Key, kv => kv.Value.ToString("yyyy-MM-dd")),
            GamesThrough = games.Max(g => g.Date).ToString("yyyy-MM-dd"),
        };
        File.WriteAllText(Settings.ModelJson, JsonSerializer.Serialize(model, Json));
        File.WriteAllText(Settings.MetricsJson, JsonSerializer.Serialize(metrics, Json));
        return metrics;
    }

    public static ModelFile Load() =>
        JsonSerializer.Deserialize<ModelFile>(File.ReadAllText(Settings.ModelJson), Json)
        ?? throw new InvalidOperationException("model.json missing: run `train` first");

    public static string MetricsText() => File.Exists(Settings.MetricsJson) ? File.ReadAllText(Settings.MetricsJson) : "{}";
}

/// <summary>P(home win) for a matchup, with Elo adjustments for missing players.</summary>
public sealed class Predictor(ModelFile m)
{
    readonly Logistic _lr = new(m.Coef, m.Intercept);
    readonly Dictionary<string, DateOnly> _last = m.LastPlayed.ToDictionary(kv => kv.Key, kv => DateOnly.Parse(kv.Value));

    /// <summary>Logit change per 100 Elo points: lets the browser run what-if scenarios without the server.</summary>
    public double EloCoefPer100 => m.Coef[0];

    public double Rating(string team) => m.Elo.GetValueOrDefault(team, Settings.EloMean);

    public double Prob(string home, string away, DateOnly day, double eloLostHome = 0, double eloLostAway = 0)
    {
        var rh = Elo.Rest(_last, home, day);
        var ra = Elo.Rest(_last, away, day);
        var diff = (Rating(home) - eloLostHome) - (Rating(away) - eloLostAway);
        return _lr.Predict([diff / 100.0, rh - ra, rh == 1 ? 1 : 0, ra == 1 ? 1 : 0]);
    }
}
