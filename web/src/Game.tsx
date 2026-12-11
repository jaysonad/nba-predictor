import { useMemo, useState } from 'react'
import { formatOdds, homeSpread, whatIf, type OddsFormat } from './odds'
import { team } from './teams'
import type { GameView, HistoryPoint, RosterPlayer, Status } from './types'
import { clock, SOURCE_LABEL, StatusTag, TeamBadge, teamVars } from './ui'

interface RowProps {
  g: GameView
  fmt: OddsFormat
  coef: number
  open: boolean
  tracked: boolean
  flash: boolean
  onToggle: () => void
  onTrack: () => void
}

export function GameRow({ g, fmt, coef, open, tracked, flash, onToggle, onTrack }: RowProps) {
  const pHome = g.pHome
  const spread = homeSpread(pHome, coef)
  const awaySpread = spread === 'PK' ? 'PK' : spread.startsWith('-') ? `+${spread.slice(1)}` : `-${spread.slice(1)}`
  const moves = g.history.filter(h => h.player && h.note !== 'baseline').length
  const live = g.state === 'in'

  return (
    <article className={`game ${open ? 'open' : ''} ${flash ? 'flash' : ''} state-${g.state}`}>
      <header className="game-head">
        <span className={`when ${live ? 'live' : ''}`}>
          {live && <i className="dot" />}
          {g.state === 'pre' ? clock(g.start) : g.detail}
        </span>
        {moves > 0 && <span className="moved">{moves} news move{moves > 1 ? 's' : ''}</span>}
        <span className="cols" aria-hidden>
          <span>Win</span><span>Fair line</span><span>Spread</span>
        </span>
      </header>

      <TeamLine abbr={g.away.abbr} p={1 - pHome} fmt={fmt} spread={awaySpread} side={g.away}
        fav={pHome < 0.5} score={g.state !== 'pre' ? g.away.score : null} />
      <TeamLine abbr={g.home.abbr} p={pHome} fmt={fmt} spread={spread} side={g.home}
        fav={pHome >= 0.5} score={g.state !== 'pre' ? g.home.score : null} home />

      <div className="split" aria-hidden>
        <span style={{ ...teamVars(g.away.abbr), width: `${(1 - pHome) * 100}%` }} className="split-away" />
        <span style={{ ...teamVars(g.home.abbr), width: `${pHome * 100}%` }} className="split-home" />
      </div>

      <footer className="game-foot">
        <button className="link-btn" onClick={onToggle} aria-expanded={open}>
          {open ? 'Hide details' : 'Timeline & what-if'} <span className={`chev ${open ? 'up' : ''}`}>⌄</span>
        </button>
        <button className={`track-btn ${tracked ? 'on' : ''}`} onClick={onTrack} aria-pressed={tracked}>
          {tracked ? '★ Tracking' : '☆ Track'}
        </button>
      </footer>

      {open && <GameDetail g={g} coef={coef} fmt={fmt} />}
    </article>
  )
}

function TeamLine({ abbr, p, fmt, spread, side, fav, score, home = false }: {
  abbr: string; p: number; fmt: OddsFormat; spread: string; side: GameView['home']
  fav: boolean; score: number | null; home?: boolean
}) {
  const t = team(abbr)
  const hurt = side.missing.filter(m => m.eloLost >= 1).sort((a, b) => b.eloLost - a.eloLost)
  return (
    <div className="team-line">
      <TeamBadge abbr={abbr} />
      <div className="team-name">
        <strong>{t.city} {t.name}</strong>
        <span className="sub">
          {home ? 'Home' : 'Away'} · Elo {side.elo}
          {side.lost >= 1 && <em className="elo-hit"> −{Math.round(side.lost)} injuries</em>}
        </span>
        {hurt.length > 0 && (
          <span className="hurt">
            {hurt.slice(0, 3).map(m => (
              <span key={m.name} className="hurt-item" title={`costs ${m.eloLost} Elo`}>
                {m.name.split(' ').slice(-1)[0]} <StatusTag status={m.status} />
              </span>
            ))}
            {hurt.length > 3 && <span className="more">+{hurt.length - 3}</span>}
          </span>
        )}
      </div>
      {score !== null && <span className="score">{score}</span>}
      <div className="tiles">
        <span className={`tile ${fav ? 'fav' : ''}`} key={`p-${Math.round(p * 1000)}`}>{formatOdds(p, 'pct')}</span>
        <span className="tile" key={`o-${fmt}-${Math.round(p * 1000)}`}>{fmt === 'pct' ? formatOdds(p, 'us') : formatOdds(p, fmt)}</span>
        <span className="tile">{spread}</span>
      </div>
    </div>
  )
}

function GameDetail({ g, coef, fmt }: { g: GameView; coef: number; fmt: OddsFormat }) {
  const [tab, setTab] = useState<'timeline' | 'whatif'>('timeline')
  return (
    <div className="detail">
      <div className="seg" role="tablist">
        <button role="tab" aria-selected={tab === 'timeline'} className={tab === 'timeline' ? 'on' : ''} onClick={() => setTab('timeline')}>Timeline</button>
        <button role="tab" aria-selected={tab === 'whatif'} className={tab === 'whatif' ? 'on' : ''} onClick={() => setTab('whatif')}>What-if</button>
      </div>
      {tab === 'timeline' ? <Timeline g={g} /> : <WhatIf g={g} coef={coef} fmt={fmt} />}
    </div>
  )
}

/** Step chart of P(home win) over time. Hover or arrow keys to inspect each move and the news behind it. */
function Timeline({ g }: { g: GameView }) {
  const pts: HistoryPoint[] = g.history.length ? g.history : [{ time: new Date().toISOString(), p: g.pHome, note: null, source: null, player: null, status: null }]
  const [hover, setHover] = useState(pts.length - 1)
  const W = 640, H = 170, padX = 34, padY = 16
  const x = (i: number) => padX + (pts.length === 1 ? (W - 2 * padX) / 2 : (i * (W - 2 * padX)) / (pts.length - 1))
  const y = (p: number) => H - padY - p * (H - 2 * padY)
  let d = `M${x(0)},${y(pts[0].p)}`
  for (let i = 1; i < pts.length; i++) d += ` H${x(i)} V${y(pts[i].p)}`
  const cur = pts[Math.min(hover, pts.length - 1)]
  const home = team(g.home.abbr)

  return (
    <div className="timeline">
      <div className="tl-readout">
        <span className="tl-p">{Math.round(cur.p * 100)}%</span>
        <span>
          {home.name} win chance at {clock(cur.time)}
          {cur.player
            ? <> after <b>{cur.player}</b> → {cur.status} <small>({SOURCE_LABEL[cur.source ?? ''] ?? cur.source}{cur.note === 'baseline' ? ', start-up' : ''})</small></>
            : <> (opening line)</>}
        </span>
      </div>
      <svg viewBox={`0 0 ${W} ${H}`} className="tl-svg" role="img" aria-label="win probability timeline"
        tabIndex={0}
        onKeyDown={e => {
          if (e.key === 'ArrowLeft') setHover(h => Math.max(0, h - 1))
          if (e.key === 'ArrowRight') setHover(h => Math.min(pts.length - 1, h + 1))
        }}
        onMouseMove={e => {
          const r = e.currentTarget.getBoundingClientRect()
          const px = ((e.clientX - r.left) / r.width) * W
          let best = 0
          pts.forEach((_, i) => { if (Math.abs(x(i) - px) < Math.abs(x(best) - px)) best = i })
          setHover(best)
        }}>
        {[0.25, 0.5, 0.75].map(v => (
          <g key={v}>
            <line x1={padX} x2={W - padX} y1={y(v)} y2={y(v)} className={v === 0.5 ? 'grid mid' : 'grid'} />
            <text x={4} y={y(v) + 4} className="axis">{v * 100}%</text>
          </g>
        ))}
        <path d={`${d} V${H - padY} H${x(0)} Z`} className="tl-area" style={teamVars(g.home.abbr)} />
        <path d={d} className="tl-line" />
        {pts.map((h, i) => h.player && (
          <circle key={i} cx={x(i)} cy={y(h.p)} r={h.note === 'baseline' ? 2.5 : 4.5} className={`tl-dot tag-${h.status} ${h.note === 'baseline' ? 'base' : ''}`} />
        ))}
        <line x1={x(hover)} x2={x(hover)} y1={padY} y2={H - padY} className="tl-cursor" />
        <circle cx={x(hover)} cy={y(cur.p)} r={6} className="tl-knob" />
      </svg>
    </div>
  )
}

const CYCLE: Status[] = ['available', 'questionable', 'out']

function WhatIf({ g, coef, fmt }: { g: GameView; coef: number; fmt: OddsFormat }) {
  const [over, setOver] = useState<Record<string, Status>>({})
  const homeR = g.home.roster ?? []
  const awayR = g.away.roster ?? []

  const p = useMemo(() => {
    const changes = (r: RosterPlayer[]) => r.filter(pl => over[pl.name] && over[pl.name] !== pl.status)
      .map(pl => ({ eloShift: pl.eloShift, from: pl.status, to: over[pl.name] }))
    return whatIf(g.pHome, coef, changes(homeR), changes(awayR))
  }, [over, g.pHome, coef, homeR, awayR])

  const changed = Object.keys(over).length > 0
  const delta = Math.round((p - g.pHome) * 100)
  const home = team(g.home.abbr), away = team(g.away.abbr)

  return (
    <div className="whatif">
      <div className="wi-head">
        <div>
          <span className="wi-label">Scenario</span>
          <span className="wi-p">{home.name} {formatOdds(p, fmt)}</span>
          {changed && <span className={`wi-delta ${delta < 0 ? 'down' : 'up'}`}>{delta > 0 ? '+' : ''}{delta} pts vs now</span>}
        </div>
        <button className="link-btn" onClick={() => setOver({})} disabled={!changed}>Reset</button>
      </div>
      <div className="split big" aria-hidden>
        <span style={{ ...teamVars(g.away.abbr), width: `${(1 - p) * 100}%` }} className="split-away" />
        <span style={{ ...teamVars(g.home.abbr), width: `${p * 100}%` }} className="split-home" />
      </div>
      <p className="hint">Tap a status to rule a player in or out. It's calculated in your browser, and nothing is sent anywhere.</p>
      <div className="wi-cols">
        {([[away, g.away.abbr, awayR], [home, g.home.abbr, homeR]] as const).map(([t, abbr, roster]) => (
          <div key={abbr} className="wi-col">
            <h4><TeamBadge abbr={abbr} size="sm" /> {t.name}</h4>
            {roster.length === 0 && <p className="hint">No roster data.</p>}
            {roster.map(pl => {
              const s = over[pl.name] ?? pl.status
              return (
                <div key={pl.name} className="wi-row">
                  <span className="wi-name">{pl.name}<small>{pl.mpg} mpg · worth {Math.round(pl.eloShift)} Elo</small></span>
                  <span className="mini-seg" role="radiogroup" aria-label={`${pl.name} status`}>
                    {CYCLE.map(c => (
                      <button key={c} role="radio" aria-checked={s === c}
                        className={`${s === c ? 'on' : ''} opt-${c}`}
                        onClick={() => setOver(o => {
                          const n = { ...o }
                          if (c === pl.status) delete n[pl.name]; else n[pl.name] = c
                          return n
                        })}>
                        {c === 'available' ? 'IN' : c === 'questionable' ? 'Q' : 'OUT'}
                      </button>
                    ))}
                  </span>
                </div>
              )
            })}
          </div>
        ))}
      </div>
    </div>
  )
}
