# Late Scratch

NBA win probabilities that update the moment injury news lands.

A C# / .NET 10 backend trains an Elo + logistic-regression model on 13 seasons of real games, estimates how much each player is worth, and watches injury feeds. When a player's status changes, it recomputes every affected game in about a millisecond and logs the before/after. A React + TypeScript front end (Node / Vite) shows tonight's games, how each probability moved, and the news that moved it, pushed live over server-sent events.

**Demo (frozen snapshot):** https://nba-predictor-liard.vercel.app. The live version needs the .NET API running, see [Run](#run).

![dashboard](docs/dashboard.png)

> For learning and analysis only. This is not betting advice.

## How it works

| Piece | What it does |
|---|---|
| `src/NbaPredictor.Core` | Data client, Elo, logistic regression (Newton's method, written by hand), player impact, injury sources, SQLite store, live engine |
| `src/NbaPredictor.Api` | ASP.NET Core minimal API + background poller + SSE stream. Also serves the built React app |
| `src/NbaPredictor.Tools` | CLI: `fetch`, `train`, `impact`, `inject`, `report` |
| `tests/NbaPredictor.Tests` | xUnit tests (parsers, name matching, model math) |
| `web/` | React 19 + TypeScript + Vite dashboard |

**1. Historical model.** Game logs from stats.nba.com (2013-14 to today) feed a FiveThirtyEight-style Elo (K=20, home court 100, margin-of-victory multiplier, 25% offseason regression). A logistic regression then combines the Elo gap, rest-day difference and back-to-back flags.

**2. Player impact.** Each player's value is half shrunk on/off net rating (current season plus half-weighted last season, shrunk toward 0 until about 1,500 minutes) and half box-score PIE versus replacement level. That gives points per 100 possessions, scaled by minutes per game, then converted to Elo (28 Elo ≈ 1 point). It is also multiplied by the share of team games the player has actually played, so a player who has already missed most of the season doesn't get double counted. Jokić and Wembanyama come out around 6 points per game. A status turns into an expected loss: out 100%, doubtful 80%, questionable 50%, probable 15%.

**3. Injury sources** (`IInjurySource`, so adding a new one is one class):

| Source | Cost | Speed | Notes |
|---|---|---|---|
| ESPN injuries JSON | free | polled every 60 s | A player dropping off the list counts as cleared |
| NBA official injury report | free | new PDF every 15 min on game days | Parsed from word positions with PdfPig |
| X API v2 | paid (your token) | `stream`: about 1 s, `search`: your poll interval | Watches named reporters only. Off until `X_BEARER_TOKEN` is set |

Items are matched to a roster by normalized full name (no guessing from a last name alone), deduplicated, and timestamped. The newest news wins, and an older item never overwrites a newer status.

**4. Live recompute.** A status change recomputes every game that team plays today and writes the new probability, the item that caused it, and `react_ms` (time from receiving the item to the new probability) to SQLite. The API pushes a `changed` event and the page refetches.

### Why the X API and not scraping

Scraping X breaks its terms of service, gets blocked within hours (login walls, rate limits, changing markup), and would be a poor thing to show an employer. The official API is the legal way to get the same reporters' posts. Its filtered stream is as fast as anything a scraper could do. The free sources cover everything without it, just a few minutes slower.

## Model accuracy

Trained on 2014-15 to 2021-22, then scored on four seasons it never saw (2022-23 to 2025-26, 4,910 games):

| Model | Accuracy | Log loss | Brier |
|---|---|---|---|
| Always pick home team | 55.6% | 0.687 | 0.247 |
| Elo only | 65.2% | 0.627 | 0.218 |
| **Elo + rest (logistic)** | **66.4%** | **0.614** | **0.213** |

Per season: 63.7% / 65.9% / 66.8% / 69.1%. The current season to date (350 games) is at 62.9%. `dotnet run --project src/NbaPredictor.Tools -- train` reprints these into `data/metrics.json`. These numbers come from the historical model alone, because there is no historical record of pre-game injury news to backtest the injury layer against.

## Setup

Needs the .NET 10 SDK and Node 20+.

```powershell
git clone https://github.com/jaysonad/nba-predictor
cd nba-predictor
dotnet build
cd web; npm install; npm run build; cd ..
```

The repo ships with the downloaded data and a trained model in `data/`. To refresh them:

```powershell
dotnet run --project src/NbaPredictor.Tools -- fetch --refresh   # current season + players (~1 min); omit --refresh for all 13 seasons
dotnet run --project src/NbaPredictor.Tools -- train
dotnet run --project src/NbaPredictor.Tools -- impact
```

## Run

```powershell
dotnet run --project src/NbaPredictor.Api
```

This starts the poller and the API on http://127.0.0.1:5080 and serves the dashboard there. For front-end development with hot reload, run `npm run dev` in `web/` as well and open http://127.0.0.1:5173 (Vite proxies `/api` to the .NET server).

Try a live move without waiting for real news (Development mode only, localhost only):

```powershell
dotnet run --project src/NbaPredictor.Tools -- inject "Nikola Jokić" out
```

On a night with few games, `$env:SCHEDULE_DATE="2026-12-12"` before starting the API shows another day's slate.

### Environment variables

Copy `.env.example` to `.env`. It's git-ignored and read at start-up, and real environment variables take precedence.

| Variable | Default | |
|---|---|---|
| `X_BEARER_TOKEN` | (none) | X API v2 bearer token. Never hard-code it or commit it |
| `X_ACCOUNTS` | `ShamsCharania,ChrisBHaynes,Underdog__NBA` | Handles to watch. Validated as `[A-Za-z0-9_]{1,15}` |
| `X_MODE` | `search` | `search` (poll) or `stream` (filtered stream) |
| `X_POLL_SECONDS` | `60` | Search interval (minimum 15) |
| `SCHEDULE_DATE` | today (ET) | Show another day's games |
| `NBA_DATA_DIR` | `./data` | Where CSVs, model and SQLite live |

## Security notes

- Every SQL statement is parameterized (`Microsoft.Data.Sqlite`). There is no string-built SQL.
- Outside text (tweets, ESPN blurbs, PDF rows) is treated only as data. It's parsed with regexes, stripped of control characters, capped at 600 characters, rendered by React as text (no `dangerouslySetInnerHTML`), and never sent to an LLM.
- Only `https://` links from feeds become clickable, with `rel="noopener noreferrer"`.
- The API listens on 127.0.0.1 only. Host filtering blocks DNS rebinding, and responses carry a strict CSP, `nosniff`, `DENY` framing and `no-referrer` headers.
- The test `inject` endpoint exists only in Development, only from loopback, and only with validated input.
- Secrets come from environment variables or a git-ignored `.env`.
- Downloads are size-capped (8 MB per PDF) and every source runs on its own timer with timeouts, so one bad feed can't stall the rest.

## Limits

- **X API cost.** Reading posts needs a paid X API plan, and the filtered stream needs a higher tier. Check X's current pricing before turning it on. Without it you depend on ESPN and the NBA report.
- **Official report delays.** The NBA report updates every 15 minutes and teams file on their own schedule, so it is accurate but not first. ESPN entries can lag reporters by minutes.
- **Player impact is an estimate.** On/off data is noisy and the PIE blend is a heuristic. Expect it to be roughly right for stars and fuzzy for bench players.
- **No in-game model.** Probabilities are pre-game. Live scores are shown, but nothing is updated from them.
- stats.nba.com is an unofficial, undocumented endpoint and may change or rate-limit.
- For learning and analysis. Not betting advice.

## Hosting (runs without your laptop)

The API, the pollers and SQLite run on **Fly.io**: one always-on `shared-cpu-1x` machine with 512 MB of memory, plus a 1 GB volume. That costs about $3–5 a month. The Vercel front end calls it at `https://late-scratch-nba.fly.dev`. If the API is down, it falls back to the frozen snapshot.

```powershell
fly launch --no-deploy --copy-config      # once: creates the app from fly.toml
fly volumes create nba_data --size 1 --region iad
fly secrets set X_BEARER_TOKEN=...        # optional; never committed
fly deploy                                # builds the Dockerfile remotely
```

- Every morning at 10:00 UTC, the server adds the previous night's final scores (from ESPN), refits Elo and the logistic model, and re-prices the games. Player stats refresh too if stats.nba.com answers, which it often doesn't from cloud IPs.
- Browsers can call the API only from `CORS_ORIGINS`.
- Per-IP limits: 60 requests a minute, and 3 open streams. They use Fly's `Fly-Client-IP` header, so a spoofed `X-Forwarded-For` doesn't help.
- The container runs as a non-root user. The inject endpoint is off in Production.
