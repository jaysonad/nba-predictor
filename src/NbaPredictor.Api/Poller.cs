using System.Diagnostics;
using System.Threading.Channels;
using NbaPredictor.Core;
using NbaPredictor.Core.Injuries;
using NbaPredictor.Core.Live;

namespace NbaPredictor.Api;

/// <summary>Runs every injury source on its own timer (so a slow feed never delays a fast one) and keeps today's slate fresh.</summary>
public sealed class Poller(LiveEngine engine, IEnumerable<IInjurySource> sources, IHttpClientFactory factory, ILogger<Poller> log)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct)
    {
        var tasks = new List<Task> { ScheduleLoop(ct) };
        foreach (var s in sources)
        {
            engine.ReportHealth(new SourceHealth(s.Name, s.Enabled, null, s.Enabled ? null : "disabled (no credentials)", 0, 0));
            if (s.Enabled) tasks.Add(SourceLoop(s, ct));
        }
        return Task.WhenAll(tasks);
    }

    async Task ScheduleLoop(CancellationToken ct)
    {
        var http = factory.CreateClient("feeds");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // SCHEDULE_DATE=yyyy-MM-dd shows another day's slate (handy for demos on quiet nights)
                var day = DateOnly.TryParseExact(Environment.GetEnvironmentVariable("SCHEDULE_DATE"), "yyyy-MM-dd", out var d)
                    ? d : DateOnly.FromDateTime(Settings.TodayEastern());
                var games = await Schedule.TodayAsync(http, day, ct);
                engine.SetGames(games);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("schedule: {Msg}", e.Message); }
            await Task.Delay(TimeSpan.FromMinutes(5), ct);
        }
    }

    async Task SourceLoop(IInjurySource s, CancellationToken ct)
    {
        var first = true;
        while (!ct.IsCancellationRequested)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var items = await s.FetchAsync(ct);
                var seen = DateTimeOffset.UtcNow;
                var changed = engine.Ingest(items, seen, baseline: first);
                engine.ReportHealth(new SourceHealth(s.Name, true, seen, null, items.Count, sw.Elapsed.TotalMilliseconds));
                if (changed > 0) log.LogInformation("{Source}: {Changed} status change(s)", s.Name, changed);
                first = false;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                engine.ReportHealth(new SourceHealth(s.Name, true, null, e.GetType().Name + ": " + Settings.CleanText(e.Message, 160), 0, sw.Elapsed.TotalMilliseconds));
                log.LogWarning("{Source}: {Msg}", s.Name, e.Message);
            }
            await Task.Delay(s.Interval, ct);
        }
    }
}

/// <summary>Fan-out of "something changed" pings to every open SSE connection.</summary>
public sealed class Broadcaster
{
    readonly Dictionary<Guid, Channel<bool>> _subs = [];
    readonly object _lock = new();

    public ChannelReader<bool> Subscribe(out Guid id)
    {
        var ch = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        id = Guid.NewGuid();
        lock (_lock) _subs[id] = ch;
        return ch.Reader;
    }

    public void Unsubscribe(Guid id) { lock (_lock) _subs.Remove(id); }

    public void Publish() { lock (_lock) foreach (var c in _subs.Values) c.Writer.TryWrite(true); }
}
