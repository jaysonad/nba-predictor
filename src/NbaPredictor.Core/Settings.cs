using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NbaPredictor.Core;

/// <summary>Constants, paths and small helpers shared by every project.</summary>
public static partial class Settings
{
    public const int FirstSeason = 2013;                 // 2013-14 (seasons named by start year)
    public static int CurrentSeason => SeasonOf(DateOnly.FromDateTime(TodayEastern()));   // e.g. 2026 = 2026-27
    public static readonly int[] TestSeasons = [2022, 2023, 2024, 2025];  // held out, never fit on
    public const int WarmupSeasons = 1;

    // Elo (FiveThirtyEight-style)
    public const double EloMean = 1505, EloK = 20, EloHca = 100, EloRevert = 0.25;
    public const double EloPerPoint = 28;                // ~28 Elo = 1 point of spread

    public static readonly IReadOnlyDictionary<string, double> PlayProb = new Dictionary<string, double>
    {
        ["out"] = 0.0, ["doubtful"] = 0.2, ["questionable"] = 0.5, ["probable"] = 0.85, ["available"] = 1.0,
    };

    public static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    public static string DataDir { get; } = FindDataDir();
    public static string GamesCsv => Path.Combine(DataDir, "games.csv");
    public static string ImpactCsv => Path.Combine(DataDir, "player_impact.csv");
    public static string ModelJson => Path.Combine(DataDir, "model.json");
    public static string MetricsJson => Path.Combine(DataDir, "metrics.json");
    public static string DbPath => Path.Combine(DataDir, "live.sqlite3");
    public static string PlayersCsv(int season) => Path.Combine(DataDir, $"players_{season}.csv");

    /// <summary>
    /// Hosted mode: the image ships the trained model and CSVs in NBA_SEED_DIR, and the data dir is a
    /// persistent volume. Copy a seed file over only when it is missing or the seed is newer
    /// (a new deploy), so nightly updates written to the volume survive restarts.
    /// </summary>
    public static void SeedDataDir()
    {
        var seed = Environment.GetEnvironmentVariable("NBA_SEED_DIR");
        if (string.IsNullOrWhiteSpace(seed) || !Directory.Exists(seed)) return;
        foreach (var src in Directory.EnumerateFiles(seed))
        {
            var name = Path.GetFileName(src);
            if (!(name.EndsWith(".csv") || name.EndsWith(".json"))) continue;
            var dst = Path.Combine(DataDir, name);
            if (!File.Exists(dst) || File.GetLastWriteTimeUtc(src) > File.GetLastWriteTimeUtc(dst))
                File.Copy(src, dst, overwrite: true);
        }
    }

    /// <summary>NBA seasons are named by the year they start (October).</summary>
    public static int SeasonOf(DateOnly d) => d.Month >= 8 ? d.Year : d.Year - 1;

    public static string SeasonStr(int start) => $"{start}-{(start + 1) % 100:00}";

    public static DateTime TodayEastern() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Eastern).Date;

    static string FindDataDir()
    {
        var env = Environment.GetEnvironmentVariable("NBA_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return Directory.CreateDirectory(env).FullName;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "NbaPredictor.slnx")))
                return Directory.CreateDirectory(Path.Combine(d.FullName, "data")).FullName;
        return Directory.CreateDirectory(Path.Combine(Directory.GetCurrentDirectory(), "data")).FullName;
    }

    /// <summary>"Nikola Jokić" / "Jokic, Nikola" / "Porter Jr., Michael" all become "nikola jokic" / "michael porter".</summary>
    public static string NormName(string name)
    {
        if (name.Contains(','))
        {
            var i = name.IndexOf(',');
            name = $"{name[(i + 1)..]} {name[..i]}";
        }
        var sb = new StringBuilder();
        foreach (var c in name.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        var s = sb.ToString().ToLowerInvariant().Replace("'", "").Replace(".", "").Replace("’", "");
        s = NonLetters().Replace(s, " ");
        s = Suffix().Replace(s, " ");
        return string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Strips control characters and caps length of any text from an outside source.</summary>
    public static string CleanText(string? s, int max = 600)
    {
        s = Controls().Replace(s ?? "", " ").Trim();
        return s.Length > max ? s[..max] : s;
    }

    [GeneratedRegex("[^a-z ]")] private static partial Regex NonLetters();
    [GeneratedRegex(@"\b(jr|sr|ii|iii|iv|v)\b")] private static partial Regex Suffix();
    [GeneratedRegex(@"[\x00-\x08\x0B-\x1F\x7F]")] private static partial Regex Controls();
}

/// <summary>Loads KEY=VALUE lines from the repo's .env into the process environment (never overrides, never evaluates).</summary>
public static class EnvFile
{
    public static void Load()
    {
        var path = Path.Combine(Path.GetDirectoryName(Settings.DataDir)!, ".env");
        if (!File.Exists(path)) return;
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            var eq = line.IndexOf('=');
            if (line.Length == 0 || line.StartsWith('#') || eq <= 0) continue;
            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim().Trim('"', '\'');
            if (System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Z_][A-Z0-9_]*$") && Environment.GetEnvironmentVariable(key) is null)
                Environment.SetEnvironmentVariable(key, val);
        }
    }
}
