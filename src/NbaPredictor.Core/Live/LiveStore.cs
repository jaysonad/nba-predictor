using Microsoft.Data.Sqlite;

namespace NbaPredictor.Core.Live;

/// <summary>SQLite storage for the live side. Every statement is parameterised: no string-built SQL.</summary>
public sealed class LiveStore : IDisposable
{
    readonly SqliteConnection _db;

    public LiveStore(string path)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("""
            CREATE TABLE IF NOT EXISTS items(
              id INTEGER PRIMARY KEY, source TEXT NOT NULL, player_id INTEGER NOT NULL, player_name TEXT NOT NULL,
              team TEXT, status TEXT NOT NULL, text TEXT, url TEXT, source_time TEXT NOT NULL, seen_time TEXT NOT NULL,
              applied INTEGER NOT NULL DEFAULT 0,
              UNIQUE(source, player_id, status, source_time));
            CREATE TABLE IF NOT EXISTS player_status(
              player_id INTEGER PRIMARY KEY, status TEXT NOT NULL, source TEXT NOT NULL,
              source_time TEXT NOT NULL, item_id INTEGER);
            CREATE TABLE IF NOT EXISTS predictions(
              id INTEGER PRIMARY KEY, game_id TEXT NOT NULL, time TEXT NOT NULL, p_home REAL NOT NULL,
              lost_home REAL NOT NULL, lost_away REAL NOT NULL, item_id INTEGER, note TEXT);
            CREATE INDEX IF NOT EXISTS ix_pred_game ON predictions(game_id, id);
            CREATE TABLE IF NOT EXISTS reactions(
              id INTEGER PRIMARY KEY, item_id INTEGER NOT NULL, game_id TEXT NOT NULL, p_before REAL NOT NULL,
              p_after REAL NOT NULL, source_time TEXT NOT NULL, seen_time TEXT NOT NULL,
              recomputed_time TEXT NOT NULL, react_ms REAL NOT NULL);
            """);
    }

    public void Dispose() => _db.Dispose();

    void Exec(string sql) { using var c = _db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }

    SqliteCommand Cmd(string sql, params (string Name, object? Value)[] ps)
    {
        var c = _db.CreateCommand();
        c.CommandText = sql;
        foreach (var (n, v) in ps) c.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return c;
    }

    static string T(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

    /// <summary>Returns the new row id, or null when this exact item was already stored (dedupe).</summary>
    public long? InsertItem(string source, int playerId, string name, string? team, string status, string text,
        string? url, DateTimeOffset sourceTime, DateTimeOffset seen)
    {
        using var c = Cmd("""
            INSERT OR IGNORE INTO items(source, player_id, player_name, team, status, text, url, source_time, seen_time)
            VALUES($s, $p, $n, $t, $st, $x, $u, $sat, $see) RETURNING id;
            """, ("$s", source), ("$p", playerId), ("$n", name), ("$t", team), ("$st", status), ("$x", text),
            ("$u", url), ("$sat", T(sourceTime)), ("$see", T(seen)));
        var r = c.ExecuteScalar();
        return r is long id ? id : null;
    }

    public void MarkApplied(long itemId)
    {
        using var c = Cmd("UPDATE items SET applied = 1 WHERE id = $id", ("$id", itemId));
        c.ExecuteNonQuery();
    }

    public (string Status, DateTimeOffset SourceTime)? CurrentStatus(int playerId)
    {
        using var c = Cmd("SELECT status, source_time FROM player_status WHERE player_id = $p", ("$p", playerId));
        using var r = c.ExecuteReader();
        return r.Read() ? (r.GetString(0), DateTimeOffset.Parse(r.GetString(1))) : null;
    }

    public void SetStatus(int playerId, string status, string source, DateTimeOffset sourceTime, long itemId)
    {
        using var c = Cmd("""
            INSERT INTO player_status(player_id, status, source, source_time, item_id) VALUES($p, $s, $src, $t, $i)
            ON CONFLICT(player_id) DO UPDATE SET status = $s, source = $src, source_time = $t, item_id = $i;
            """, ("$p", playerId), ("$s", status), ("$src", source), ("$t", T(sourceTime)), ("$i", itemId));
        c.ExecuteNonQuery();
    }

    public Dictionary<int, string> AllStatuses()
    {
        using var c = Cmd("SELECT player_id, status FROM player_status");
        using var r = c.ExecuteReader();
        var d = new Dictionary<int, string>();
        while (r.Read()) d[r.GetInt32(0)] = r.GetString(1);
        return d;
    }

    public double? LastProb(string gameId)
    {
        using var c = Cmd("SELECT p_home FROM predictions WHERE game_id = $g ORDER BY id DESC LIMIT 1", ("$g", gameId));
        return c.ExecuteScalar() is double p ? p : null;
    }

    public void AddPrediction(string gameId, DateTimeOffset t, double p, double lostHome, double lostAway, long? itemId, string note)
    {
        using var c = Cmd("""
            INSERT INTO predictions(game_id, time, p_home, lost_home, lost_away, item_id, note)
            VALUES($g, $t, $p, $lh, $la, $i, $n)
            """, ("$g", gameId), ("$t", T(t)), ("$p", p), ("$lh", lostHome), ("$la", lostAway), ("$i", itemId), ("$n", note));
        c.ExecuteNonQuery();
    }

    public void AddReaction(long itemId, string gameId, double before, double after, DateTimeOffset sourceTime,
        DateTimeOffset seen, DateTimeOffset recomputed)
    {
        using var c = Cmd("""
            INSERT INTO reactions(item_id, game_id, p_before, p_after, source_time, seen_time, recomputed_time, react_ms)
            VALUES($i, $g, $b, $a, $st, $se, $rc, $ms)
            """, ("$i", itemId), ("$g", gameId), ("$b", before), ("$a", after), ("$st", T(sourceTime)),
            ("$se", T(seen)), ("$rc", T(recomputed)), ("$ms", (recomputed - seen).TotalMilliseconds));
        c.ExecuteNonQuery();
    }

    internal List<Dictionary<string, object?>> Query(string sql, params (string, object?)[] ps)
    {
        using var c = Cmd(sql, ps);
        using var r = c.ExecuteReader();
        var rows = new List<Dictionary<string, object?>>();
        while (r.Read())
        {
            var d = new Dictionary<string, object?>();
            for (var i = 0; i < r.FieldCount; i++) d[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(d);
        }
        return rows;
    }
}
