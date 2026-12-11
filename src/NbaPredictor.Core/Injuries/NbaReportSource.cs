using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace NbaPredictor.Core.Injuries;

/// <summary>
/// The NBA's official injury report: a PDF published every 15 minutes on game days at
/// ak-static.cms.nba.com/referee/injury/Injury-Report_YYYY-MM-DD_HH_MMAM.pdf
/// </summary>
public sealed partial class NbaReportSource(HttpClient http) : IInjurySource
{
    const long MaxBytes = 8 * 1024 * 1024;
    const int LookbackSlots = 4 * 30;          // 30 hours of slots on a cold start
    DateTime? _lastSlot;                       // Eastern time of the newest report we have read

    public string Name => "nba_report";
    public TimeSpan Interval => TimeSpan.FromSeconds(120);
    public bool Enabled => true;

    public static string UrlFor(DateTime slotEt) =>
        $"https://ak-static.cms.nba.com/referee/injury/Injury-Report_{slotEt:yyyy-MM-dd}_{slotEt:hh}_{slotEt:mm}{(slotEt.Hour < 12 ? "AM" : "PM")}.pdf";

    async Task<bool> ExistsAsync(DateTime slot, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, UrlFor(slot));
            using var resp = await http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { return false; }
    }

    public async Task<IReadOnlyList<InjuryItem>> FetchAsync(CancellationToken ct)
    {
        var nowEt = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Settings.Eastern);
        var slot = new DateTime(nowEt.Year, nowEt.Month, nowEt.Day, nowEt.Hour, nowEt.Minute - nowEt.Minute % 15, 0);
        var stop = _lastSlot ?? slot.AddMinutes(-15 * LookbackSlots);
        for (; slot > stop; slot = slot.AddMinutes(-15))
        {
            if (!await ExistsAsync(slot, ct)) continue;
            _lastSlot = slot;
            var url = UrlFor(slot);
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            if (resp.Content.Headers.ContentLength > MaxBytes) return [];
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length > MaxBytes) return [];
            var when = new DateTimeOffset(slot, Settings.Eastern.GetUtcOffset(slot));
            return Parse(bytes, when, url);
        }
        return [];
    }

    /// <summary>Rebuilds each table row from word positions, then reads "Last, First   Status   Reason".</summary>
    public static List<InjuryItem> Parse(byte[] pdf, DateTimeOffset when, string url = "")
    {
        var items = new List<InjuryItem>();
        using var doc = PdfDocument.Open(pdf);
        foreach (var page in doc.GetPages())
        {
            var rows = page.GetWords(NearestNeighbourWordExtractor.Instance)
                .GroupBy(w => Math.Round(w.BoundingBox.Bottom / 3.0))
                .OrderByDescending(g => g.Key);
            foreach (var row in rows)
            {
                var sb = new StringBuilder();
                double? right = null;
                foreach (var w in row.OrderBy(w => w.BoundingBox.Left))
                {
                    if (right is not null) sb.Append(w.BoundingBox.Left - right > 8 ? "   " : " ");
                    sb.Append(w.Text);
                    right = w.BoundingBox.Right;
                }
                items.AddRange(ParseLine(sb.ToString(), when, url));
            }
        }
        return items;
    }

    public static IEnumerable<InjuryItem> ParseLine(string line, DateTimeOffset when, string url = "")
    {
        var m = RowRe().Match(line);
        if (!m.Success) yield break;
        var status = m.Groups[3].Value.ToLowerInvariant();
        var reason = Settings.CleanText(Regex.Replace(line[(m.Index + m.Length)..], @"\s+", " "), 200).Trim(' ', '-');
        var text = $"Official report {when:hh:mm tt} ET: {m.Groups[3].Value}" + (reason.Length > 0 ? $" - {reason}" : "");
        yield return new InjuryItem("nba_report", $"{m.Groups[2].Value.Trim()} {m.Groups[1].Value.Trim()}", status, when, text, Url: url);
    }

    [GeneratedRegex(@"([A-Z][A-Za-z'.\-]*(?: [A-Z][A-Za-z'.\-]*)*),\s*([A-Z][A-Za-z'.\-]*(?: [A-Z][A-Za-z'.\-]*)*)\s{2,}(Out|Doubtful|Questionable|Probable|Available)\b")]
    private static partial Regex RowRe();
}
