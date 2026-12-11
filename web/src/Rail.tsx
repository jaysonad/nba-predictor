import { useState } from 'react'
import { formatOdds, type OddsFormat } from './odds'
import { team } from './teams'
import type { FeedItem, GameView, Reaction } from './types'
import { relTime, safeHref, SourceTag, StatusTag, TeamBadge } from './ui'

export function Tracker({ games, fmt, onOpen, onRemove }: {
  games: GameView[]; fmt: OddsFormat; onOpen: (id: string) => void; onRemove: (id: string) => void
}) {
  return (
    <section className="card tracker">
      <h3>Tracker <span className="count">{games.length}</span></h3>
      {games.length === 0 ? (
        <p className="hint">Hit ☆ Track on a game to pin it here and watch its odds move.</p>
      ) : (
        <ul>
          {games.map(g => {
            const fav = g.pHome >= 0.5 ? g.home.abbr : g.away.abbr
            const p = Math.max(g.pHome, 1 - g.pHome)
            return (
              <li key={g.id}>
                <button className="tr-main" onClick={() => onOpen(g.id)}>
                  <TeamBadge abbr={g.away.abbr} size="sm" /> <span className="at">@</span> <TeamBadge abbr={g.home.abbr} size="sm" />
                  <span className="tr-fav">{team(fav).name} {formatOdds(p, fmt)}</span>
                </button>
                <button className="x" aria-label="Stop tracking" onClick={() => onRemove(g.id)}>×</button>
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}

export function Activity({ reactions, feed, now, gameLabel }: {
  reactions: Reaction[]; feed: FeedItem[]; now: number; gameLabel: (id: string) => string
}) {
  const [tab, setTab] = useState<'moves' | 'wire'>('moves')
  const [src, setSrc] = useState<string>('all')
  const sources = ['all', ...Array.from(new Set(feed.map(f => f.source)))]
  const items = src === 'all' ? feed : feed.filter(f => f.source === src)

  return (
    <section className="card activity">
      <div className="seg" role="tablist">
        <button role="tab" aria-selected={tab === 'moves'} className={tab === 'moves' ? 'on' : ''} onClick={() => setTab('moves')}>
          Odds moves <span className="count">{reactions.length}</span>
        </button>
        <button role="tab" aria-selected={tab === 'wire'} className={tab === 'wire' ? 'on' : ''} onClick={() => setTab('wire')}>
          News wire <span className="count">{feed.length}</span>
        </button>
      </div>

      {tab === 'moves' ? (
        reactions.length === 0 ? <p className="hint">No news has moved a line yet.</p> : (
          <ol className="moves">
            {reactions.map(r => {
              const d = Math.round((r.after - r.before) * 100)
              return (
                <li key={r.id}>
                  <SourceTag source={r.source} />
                  <div className="mv-body">
                    <b>{r.player}</b> <StatusTag status={r.status} />
                    <small>{gameLabel(r.gameId)} · reacted in {r.reactMs < 1 ? '<1' : r.reactMs.toFixed(0)} ms · {relTime(r.recomputedTime, now)} ago</small>
                  </div>
                  <span className={`mv-delta ${d < 0 ? 'down' : 'up'}`}>
                    {Math.round(r.before * 100)}→{Math.round(r.after * 100)}
                  </span>
                </li>
              )
            })}
          </ol>
        )
      ) : (
        <>
          <div className="chips small">
            {sources.map(s => (
              <button key={s} className={`chip ${src === s ? 'on' : ''}`} onClick={() => setSrc(s)}>
                {s === 'all' ? 'All' : s === 'nba_report' ? 'NBA report' : s === 'manual' ? 'Test' : s.toUpperCase()}
              </button>
            ))}
          </div>
          <ol className="wire">
            {items.map(it => {
              const href = safeHref(it.url)
              return (
                <li key={it.id} className={it.applied ? '' : 'dup'}>
                  <div className="wire-head">
                    <SourceTag source={it.source} />
                    <b>{it.player}</b>
                    {it.team && <span className="muted">{it.team}</span>}
                    <StatusTag status={it.status} />
                    <time>{relTime(it.seenTime, now)}</time>
                  </div>
                  {it.text && <p>{href ? <a href={href} target="_blank" rel="noopener noreferrer">{it.text}</a> : it.text}</p>}
                </li>
              )
            })}
          </ol>
        </>
      )}
    </section>
  )
}
