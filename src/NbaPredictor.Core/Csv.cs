using System.Globalization;
using System.Text;

namespace NbaPredictor.Core;

/// <summary>Minimal RFC-4180 CSV reader/writer (quoted fields, invariant culture).</summary>
public static class Csv
{
    public static void Write(string path, IEnumerable<string> header, IEnumerable<IEnumerable<object?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', header.Select(Quote)));
        foreach (var r in rows)
            sb.AppendLine(string.Join(',', r.Select(v => Quote(Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""))));
        File.WriteAllText(path, sb.ToString());
    }

    public static List<Dictionary<string, string>> Read(string path)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length == 0) return [];
        var head = Split(lines[0]);
        return lines.Skip(1).Where(l => l.Length > 0).Select(l =>
        {
            var f = Split(l);
            var d = new Dictionary<string, string>();
            for (var i = 0; i < head.Count; i++) d[head[i]] = i < f.Count ? f[i] : "";
            return d;
        }).ToList();
    }

    public static double D(this Dictionary<string, string> r, string k) =>
        double.TryParse(r.GetValueOrDefault(k), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    static string Quote(string s) =>
        s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    static List<string> Split(string line)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        var q = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (q)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') q = false;
                else sb.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        res.Add(sb.ToString());
        return res;
    }
}
