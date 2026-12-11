using System.Text.RegularExpressions;

namespace NbaPredictor.Core.Injuries;

public sealed record InjuryItem(string Source, string PlayerName, string Status, DateTimeOffset SourceTime,
    string Text = "", string? Team = null, string? Url = null);

/// <summary>Anything that can produce injury news. New feeds plug in by implementing this.</summary>
public interface IInjurySource
{
    string Name { get; }
    TimeSpan Interval { get; }
    bool Enabled { get; }
    Task<IReadOnlyList<InjuryItem>> FetchAsync(CancellationToken ct);
}

/// <summary>Reads a status out of a short news blurb. Regex only: outside text is never executed or fed to a model.</summary>
public static partial class StatusParser
{
    static readonly (Regex Re, string? Status)[] Rules =
    [
        (UpDown(), null),
        (OutRe(), "out"),
        (new Regex(@"\bdoubtful\b", RegexOptions.IgnoreCase), "doubtful"),
        (new Regex(@"\bquestionable\b|\bgame[- ]time decision\b", RegexOptions.IgnoreCase), "questionable"),
        (new Regex(@"\bprobable\b", RegexOptions.IgnoreCase), "probable"),
        (AvailRe(), "available"),
    ];

    public static string? Parse(string text)
    {
        foreach (var (re, status) in Rules)
        {
            var m = re.Match(text);
            if (m.Success) return status ?? m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    [GeneratedRegex(@"\b(?:upgraded|downgraded) to (out|doubtful|questionable|probable|available)\b", RegexOptions.IgnoreCase)]
    private static partial Regex UpDown();
    [GeneratedRegex(@"\bruled out\b|\bwill not play\b|\bwon'?t play\b|\bwill miss\b|\bout for\b|\bsidelined\b|\bis out\b|\b(?:listed|remains) out\b|\bwon'?t return\b", RegexOptions.IgnoreCase)]
    private static partial Regex OutRe();
    [GeneratedRegex(@"\bwill play\b|\bis available\b|\bcleared to play\b|\bwill return\b|\bset to return\b|\bwill start\b|\bin the starting lineup\b|\bwill suit up\b", RegexOptions.IgnoreCase)]
    private static partial Regex AvailRe();
}

/// <summary>Maps any spelling of a player's name to the player (and team) from the impact table.</summary>
public sealed class Roster
{
    readonly Dictionary<string, List<Player>> _byKey;
    readonly List<string> _keysLongestFirst;

    public Roster(IEnumerable<Player> players)
    {
        _byKey = players.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.ToList());
        _keysLongestFirst = _byKey.Keys.OrderByDescending(k => k.Length).ToList();
    }

    public IEnumerable<Player> All => _byKey.Values.SelectMany(v => v);

    public Player? Match(string name, string? team = null)
    {
        if (!_byKey.TryGetValue(Settings.NormName(name), out var c)) return null;
        if (c.Count == 1) return c[0];
        return team is null ? null : c.FirstOrDefault(p => p.Team == team);
    }

    /// <summary>Full-name mentions in free text, in order. No last-name-only guessing (too many false hits).</summary>
    public List<(int Pos, Player Player)> FindInText(string text)
    {
        var t = " " + Settings.NormName(text.Replace(",", " ")) + " ";
        var used = new List<(int, int)>();
        var hits = new List<(int, Player)>();
        foreach (var k in _keysLongestFirst)
        {
            var from = 0;
            int i;
            while ((i = t.IndexOf(" " + k + " ", from, StringComparison.Ordinal)) >= 0)
            {
                from = i + 1;
                if (used.Any(u => i >= u.Item1 && i < u.Item2)) continue;
                used.Add((i, i + k.Length + 2));
                if (_byKey[k].Count == 1) hits.Add((i, _byKey[k][0]));
            }
        }
        return hits.OrderBy(h => h.Item1).ToList();
    }
}
