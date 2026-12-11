import type { FeedItem, GameView, HistoryPoint, Metrics, Reaction, SourceHealth, Status } from './types'

export const pct = (p: number) => `${Math.round(p * 100)}`
const clock = (iso: string) =>
  new Date(iso).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit', second: '2-digit' })
const SOURCE_LABEL: Record<string, string> = { espn: 'ESPN', nba_report: 'NBA', x: 'X', manual: 'TEST' }
const STATUS_SHORT: Record<Status, string> = { out: 'OUT', doubtful: 'DBT', questionable: 'Q', probable: 'PROB', available: 'IN' }

/** Only http(s) links from feeds become clickable; anything else renders as plain text. */
const safeHref = (u: string | null) => (u && /^https:\/\//i.test(u) ? u : undefined)

function relTime(iso: string, now: number) {
  const s = Math.max(0, Math.round((now - new Date(iso).getTime()) / 1000))
  if (s < 60) return `${s}s ago`
  if (s < 3600) return `${Math.round(s / 60)}m ago`
  if (s < 86400) return `${Math.round(s / 3600)}h ago`
  return `${Math.round(s / 86400)}d ago`
}

export function Sparkline({ history }: { history: HistoryPoint[] }) {
  const W = 260, H = 54, pad = 5
  if (history.length === 0) return <svg className="spark" viewBox={`0 0 ${W} ${H}`} />
  const pts = history.length === 1 ? [history[0], history[0]] : history
  const x = (i: number) => pad + (i * (W - 2 * pad)) / (pts.length - 1)
  const y = (p: number) => H - pad - p * (H - 2 * pad)
  // step line: a probability holds until the next piece of news moves it
  let d = `M${x(0)},${y(pts[0].p)}`
  for (let i = 1; i < pts.length; i++) d += ` H${x(i)} V${y(pts[i].p)}`
  return (
    <svg className="spark" viewBox={`0 0 ${W} ${H}`} role="img" aria-label="win probability history">
      <line className="spark-mid" x1={pad} x2={W - pad} y1={y(0.5)} y2={y(0.5)} />
      <path className="spark-line" d={d} />
      {pts.map((h, i) =>
        h.player ? (
          <circle key={i} className={`spark-dot s-${h.status} ${h.note === 'baseline' ? 'base' : ''}`} cx={x(i)} cy={y(h.p)} r={h.note === 'baseline' ? 2 : 3.4}>
            <title>{`${h.player} ${h.status} (${SOURCE_LABEL[h.source ?? ''] ?? h.source}) → ${pct(h.p)}%`}</title>
          </circle>
        ) : null,
      )}
    </svg>
  )
}

export function GameCard({ g, flash }: { g: GameView; flash: boolean }) {
  const ph = g.pHome
  const fav = ph >= 0.5 ? g.home.abbr : g.away.abbr
  const tip = new Date(g.start).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })
  const moves = g.history.filter(h => h.player && h.note !== 'baseline')
  return (
    <article className={`game ${g.state} ${flash ? 'flash' : ''}`}>
      <header className="game-top">
        <span className="tip">{g.state === 'pre' ? tip : g.detail}</span>
        {g.state !== 'pre' && <span className="score">{g.away.score}–{g.home.score}</span>}
      </header>

      <div className="matchup">
        <TeamCol side={g.away} p={1 - ph} label="away" fav={fav === g.away.abbr} />
        <span className="at">@</span>
        <TeamCol side={g.home} p={ph} label="home" fav={fav === g.home.abbr} />
      </div>

      <div className="bar" aria-hidden>
        <span className="bar-away" style={{ width: `${(1 - ph) * 100}%` }} />
        <span className="bar-home" style={{ width: `${ph * 100}%` }} />
      </div>

      <Sparkline history={g.history} />
      <p className="moves">
        {moves.length === 0 ? 'No news has moved this one yet.' : `${moves.length} news-driven move${moves.length > 1 ? 's' : ''} today`}
      </p>
    </article>
  )
}

function TeamCol({ side, p, label, fav }: { side: GameView['home']; p: number; label: string; fav: boolean }) {
  return (
    <div className={`team ${label} ${fav ? 'fav' : ''}`}>
      <div className="abbr">{side.abbr}</div>
      <div className="prob">{pct(p)}<small>%</small></div>
      <div className="elo">Elo {side.elo}{side.lost > 0.5 && <em> −{Math.round(side.lost)}</em>}</div>
      <ul className="missing">
        {side.missing.filter(m => m.eloLost >= 1).sort((a, b) => b.eloLost - a.eloLost).slice(0, 4).map(m => (
          <li key={m.name} className={`chip s-${m.status}`} title={`costs ${m.eloLost} Elo`}>
            {m.name.split(' ').slice(-1)[0]} <b>{STATUS_SHORT[m.status]}</b>
          </li>
        ))}
      </ul>
    </div>
  )
}

export function Reactions({ items, now }: { items: Reaction[]; now: number }) {
  if (items.length === 0)
    return <p className="empty">Waiting for news to change a status. Every move lands here with how fast we reacted.</p>
  return (
    <ol className="reactions">
      {items.map(r => {
        const delta = r.after - r.before
        return (
          <li key={r.id}>
            <span className={`src src-${r.source}`}>{SOURCE_LABEL[r.source] ?? r.source}</span>
            <span className="who">{r.player} <b className={`s-${r.status}`}>{r.status}</b></span>
            <span className={`delta ${delta < 0 ? 'down' : 'up'}`}>
              {pct(r.before)}→{pct(r.after)}%
            </span>
            <span className="speed" title="time from receiving the item to the new probability">
              {r.reactMs < 1 ? '<1' : r.reactMs.toFixed(0)} ms
            </span>
            <time>{relTime(r.recomputedTime, now)}</time>
          </li>
        )
      })}
    </ol>
  )
}

export function Wire({ items, now }: { items: FeedItem[]; now: number }) {
  return (
    <ol className="wire">
      {items.map(it => (
        <li key={it.id} className={it.applied ? 'applied' : 'dup'}>
          <div className="wire-head">
            <span className={`src src-${it.source}`}>{SOURCE_LABEL[it.source] ?? it.source}</span>
            <strong>{it.player}</strong>
            <span className="team-tag">{it.team}</span>
            <b className={`s-${it.status}`}>{it.status}</b>
            <time title={`published ${it.sourceTime}`}>{relTime(it.seenTime, now)}</time>
          </div>
          {it.text && (
            <p>
              {safeHref(it.url) ? <a href={safeHref(it.url)} target="_blank" rel="noopener noreferrer">{it.text}</a> : it.text}
            </p>
          )}
        </li>
      ))}
    </ol>
  )
}

export function Sources({ list, connected, snapshot = false }: { list: SourceHealth[]; connected: boolean; snapshot?: boolean }) {
  return (
    <ul className="sources">
      {snapshot ? <li className="wait">snapshot</li> : <li className={connected ? 'ok' : 'bad'}>live push</li>}
      {list.map(s => (
        <li key={s.name} className={!s.enabled ? 'off' : s.lastError ? 'bad' : s.lastOk ? 'ok' : 'wait'}
            title={s.lastError ?? (s.lastOk ? `last read ${clock(s.lastOk)}, ${s.lastCount} items, ${s.lastFetchMs.toFixed(0)} ms` : 'starting')}>
          {SOURCE_LABEL[s.name] ?? s.name}{!s.enabled && ' (add token)'}
        </li>
      ))}
    </ul>
  )
}

export function ModelStrip({ m }: { m: Metrics | null }) {
  if (!m) return null
  const rows: [string, keyof Metrics['test']][] = [['Always pick home', 'alwaysHome'], ['Elo only', 'elo'], ['Elo + rest (logistic)', 'logistic']]
  return (
    <section className="model">
      <h2>How good is the base model?</h2>
      <p className="model-note">
        Trained on {m.trainSeasons}. Scored on {m.testSeasons}, seasons it never saw ({m.test.logistic.games.toLocaleString()} games).
      </p>
      <table>
        <thead><tr><th /><th>Accuracy</th><th>Log loss</th><th>Brier</th></tr></thead>
        <tbody>
          {rows.map(([label, k]) => (
            <tr key={k} className={k === 'logistic' ? 'ours' : ''}>
              <th>{label}</th>
              <td>{(m.test[k].accuracy * 100).toFixed(1)}%</td>
              <td>{m.test[k].logLoss.toFixed(3)}</td>
              <td>{m.test[k].brier.toFixed(3)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="model-note">Lower log loss / Brier is better. Injury adjustments sit on top of this and only apply to live games.</p>
    </section>
  )
}
