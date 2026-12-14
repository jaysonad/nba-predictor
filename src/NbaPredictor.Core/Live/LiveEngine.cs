using System.Diagnostics;
using NbaPredictor.Core.Injuries;

namespace NbaPredictor.Core.Live;

public sealed record SourceHealth(string Name, bool Enabled, DateTimeOffset? LastOk, string? LastError, int LastCount, double LastFetchMs);

/// <summary>
/// Takes injury items from any source, dedupes them, keeps one current status per player
/// (newest news wins), and recomputes affected games the moment a status changes.
/// </summary>
public sealed class LiveEngine : IDisposable
{
    readonly object _lock = new();
    readonly LiveStore _store;
    Predictor _predictor;
    Dictionary<int, Player> _players;
    readonly Dictionary<string, SourceHealth> _health = [];
    List<ScheduledGame> _games = [];

    public Roster Roster { get; private set; }
    public event Action? Changed;

    public LiveEngine(string dbPath)
    {
        _store = new LiveStore(dbPath);
        _predictor = new Predictor(Trainer.Load());
        var players = PlayerImpact.Load();
        _players = players.ToDictionary(p => p.Id);
        Roster = new Roster(players);
    }

    public void Dispose() => _store.Dispose();

    /// <summary>Re-read model.json and the player table after a nightly refresh, then re-price today's games.</summary>
    public void ReloadModel()
    {
        var predictor = new Predictor(Trainer.Load());
        var players = PlayerImpact.Load();
        lock (_lock)
        {
            _predictor = predictor;
            _players = players.ToDictionary(p => p.Id);
            Roster = new Roster(players);
            foreach (var g in _games.Where(g => g.State == "pre"))
            {
                var (p, lh, la) = Compute(g);
                _store.AddPrediction(g.Id, DateTimeOffset.UtcNow, p, lh, la, null, "model refresh");
            }
        }
        Changed?.Invoke();
    }

    public void SetGames(List<ScheduledGame> games)
    {
        lock (_lock)
        {
            _games = games;
            foreach (var g in games.Where(g => _store.LastProb(g.Id) is null))
            {
                var (p, lh, la) = Compute(g);
                _store.AddPrediction(g.Id, DateTimeOffset.UtcNow, p, lh, la, null, "opening");
            }
        }
        Changed?.Invoke();
    }

    public void ReportHealth(SourceHealth h) { lock (_lock) _health[h.Name] = h; }

    double EloLost(string team, Dictionary<int, string> statuses, List<object>? detail = null)
    {
        var lost = 0.0;
        foreach (var (id, status) in statuses)
        {
            if (!_players.TryGetValue(id, out var pl) || pl.Team != team || status == "available") continue;
            var l = (1 - Settings.PlayProb[status]) * pl.EloShift;
            lost += l;
            detail?.Add(new { pl.Name, status, eloLost = Math.Round(l, 1), pl.EloShift });
        }
        return lost;
    }

    (double P, double LostHome, double LostAway) Compute(ScheduledGame g)
    {
        var st = _store.AllStatuses();
        var lh = EloLost(g.Home, st);
        var la = EloLost(g.Away, st);
        return (_predictor.Prob(g.Home, g.Away, g.Day, lh, la), lh, la);
    }

    /// <summary>
    /// Apply a batch from one source. baseline = first read of a source after start-up: its items are
    /// recorded but not logged as "reactions" (they are old news, not something we raced to).
    /// Returns how many player statuses changed.
    /// </summary>
    public int Ingest(IReadOnlyList<InjuryItem> items, DateTimeOffset seen, bool baseline = false)
    {
        var changed = 0;
        lock (_lock)
        {
            foreach (var it in items.OrderBy(i => i.SourceTime))
            {
                if (!Settings.PlayProb.ContainsKey(it.Status)) continue;
                var pl = Roster.Match(it.PlayerName, it.Team);
                if (pl is null) continue;                                   // not a rostered player we model
                var id = _store.InsertItem(it.Source, pl.Id, pl.Name, pl.Team, it.Status, Settings.CleanText(it.Text),
                    SafeUrl(it.Url), it.SourceTime, seen);
                if (id is null) continue;                                    // exact duplicate
                var cur = _store.CurrentStatus(pl.Id);
                if (cur is { } c && (c.Status == it.Status || c.SourceTime > it.SourceTime)) continue;  // same news, or older
                if (cur is null && it.Status == "available") continue;      // healthy -> healthy

                var affected = _games.Where(g => g.State != "post" && (g.Home == pl.Team || g.Away == pl.Team)).ToList();
                var before = affected.ToDictionary(g => g.Id, g => _store.LastProb(g.Id) ?? Compute(g).P);
                var sw = Stopwatch.StartNew();
                _store.SetStatus(pl.Id, it.Status, it.Source, it.SourceTime, id.Value);
                _store.MarkApplied(id.Value);
                changed++;
                foreach (var g in affected)
                {
                    var (p, lh, la) = Compute(g);
                    var now = seen + sw.Elapsed;
                    _store.AddPrediction(g.Id, now, p, lh, la, id.Value, baseline ? "baseline" : $"{pl.Name} {it.Status}");
                    if (!baseline) _store.AddReaction(id.Value, g.Id, before[g.Id], p, it.SourceTime, seen, now);
                }
            }
        }
        if (changed > 0) Changed?.Invoke();
        return changed;
    }

    static string? SafeUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u.ToString() : null;

    /// <summary>Everything the dashboard needs, in one object.</summary>
    public object Snapshot()
    {
        lock (_lock)
        {
            var st = _store.AllStatuses();
            var games = _games.Select(g =>
            {
                var hd = new List<object>();
                var ad = new List<object>();
                var lh = EloLost(g.Home, st, hd);
                var la = EloLost(g.Away, st, ad);
                object Roster(string team) => _players.Values.Where(pl => pl.Team == team && pl.EloShift >= 3)
                    .OrderByDescending(pl => pl.EloShift).Take(8)
                    .Select(pl => new { pl.Name, status = st.GetValueOrDefault(pl.Id, "available"), pl.EloShift, pl.Mpg }).ToList();
                var history = _store.Query("""
                    SELECT p.time, p.p_home AS p, p.note, i.source, i.player_name AS player, i.status
                    FROM predictions p LEFT JOIN items i ON i.id = p.item_id
                    WHERE p.game_id = $g ORDER BY p.id DESC LIMIT 60
                    """, ("$g", g.Id));
                history.Reverse();
                return new
                {
                    g.Id, start = g.Start, g.State, g.Detail,
                    home = new { abbr = g.Home, elo = Math.Round(_predictor.Rating(g.Home)), lost = Math.Round(lh, 1), score = g.HomeScore, missing = hd, roster = Roster(g.Home) },
                    away = new { abbr = g.Away, elo = Math.Round(_predictor.Rating(g.Away)), lost = Math.Round(la, 1), score = g.AwayScore, missing = ad, roster = Roster(g.Away) },
                    pHome = _store.LastProb(g.Id) ?? _predictor.Prob(g.Home, g.Away, g.Day, lh, la),
                    history,
                };
            }).ToList();

            var feed = _store.Query("""
                SELECT id, source, player_name AS player, team, status, text, url, source_time AS sourceTime,
                       seen_time AS seenTime, applied FROM items ORDER BY id DESC LIMIT 40
                """);
            var reactions = _store.Query("""
                SELECT r.id, r.game_id AS gameId, r.p_before AS before, r.p_after AS after, r.source_time AS sourceTime,
                       r.seen_time AS seenTime, r.recomputed_time AS recomputedTime, r.react_ms AS reactMs,
                       i.source, i.player_name AS player, i.status, i.team
                FROM reactions r JOIN items i ON i.id = r.item_id ORDER BY r.id DESC LIMIT 30
                """);
            return new
            {
                now = DateTimeOffset.UtcNow,
                day = (_games.FirstOrDefault()?.Day ?? DateOnly.FromDateTime(Settings.TodayEastern())).ToString("yyyy-MM-dd"),
                eloCoef = _predictor.EloCoefPer100,
                games, feed, reactions,
                sources = _health.Values.OrderBy(h => h.Name),
            };
        }
    }
}
