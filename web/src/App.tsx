import { useEffect, useMemo, useRef, useState } from 'react'
import { GameRow } from './Game'
import type { OddsFormat } from './odds'
import { Activity, Tracker } from './Rail'
import { loadChoice, loadList, save } from './storage'
import { team } from './teams'
import type { GameView } from './types'
import { HowView, ModelView } from './Views'
import { useLive } from './useLive'

type View = 'games' | 'model' | 'how'
type Filter = 'all' | 'injuries' | 'close' | 'moved'
type Sort = 'time' | 'fav' | 'close'

const FORMATS = ['pct', 'us', 'dec'] as const
const GAME_ID = /^[0-9A-Za-z]{1,20}$/
const FALLBACK_COEF = 0.53

export default function App() {
  const { state, metrics, error, connected, mode } = useLive()
  const SNAPSHOT = mode === 'snapshot'
  const [view, setView] = useState<View>('games')
  const [fmt, setFmt] = useState<OddsFormat>(() => loadChoice('ls.fmt', FORMATS, 'pct'))
  const [tracked, setTracked] = useState<string[]>(() => loadList('ls.tracked', id => GAME_ID.test(id)))
  const [open, setOpen] = useState<string | null>(null)
  const [filter, setFilter] = useState<Filter>('all')
  const [sort, setSort] = useState<Sort>('time')
  const [query, setQuery] = useState('')
  const [tick, setTick] = useState(() => Date.now())
  const [flash, setFlash] = useState<Set<string>>(new Set())
  const lastReaction = useRef<number | null>(null)

  const now = SNAPSHOT && state ? Date.parse(state.now) : tick
  const coef = state?.eloCoef && Number.isFinite(state.eloCoef) ? state.eloCoef : FALLBACK_COEF

  useEffect(() => { const t = window.setInterval(() => setTick(Date.now()), 5000); return () => window.clearInterval(t) }, [])
  useEffect(() => save('ls.fmt', fmt), [fmt])
  useEffect(() => save('ls.tracked', tracked), [tracked])

  // flash the games a brand-new piece of news just moved
  useEffect(() => {
    const top = state?.reactions[0]
    if (!top) return
    const prev = lastReaction.current
    lastReaction.current = top.id
    if (prev === null || top.id <= prev) return
    setFlash(new Set(state!.reactions.filter(r => r.id > prev).map(r => r.gameId)))
    const t = window.setTimeout(() => setFlash(new Set()), 2600)
    return () => window.clearTimeout(t)
  }, [state])

  const games = useMemo(() => {
    const q = query.trim().toLowerCase()
    let list = (state?.games ?? []).filter(g => {
      if (q) {
        const hay = [g.home.abbr, g.away.abbr, team(g.home.abbr).name, team(g.away.abbr).name, team(g.home.abbr).city, team(g.away.abbr).city]
          .join(' ').toLowerCase()
        if (!hay.includes(q)) return false
      }
      if (filter === 'injuries') return g.home.lost + g.away.lost >= 15
      if (filter === 'close') return Math.abs(g.pHome - 0.5) <= 0.1
      if (filter === 'moved') return g.history.some(h => h.player && h.note !== 'baseline')
      return true
    })
    if (sort === 'fav') list = [...list].sort((a, b) => Math.abs(b.pHome - 0.5) - Math.abs(a.pHome - 0.5))
    if (sort === 'close') list = [...list].sort((a, b) => Math.abs(a.pHome - 0.5) - Math.abs(b.pHome - 0.5))
    return list
  }, [state, query, filter, sort])

  const byId = useMemo(() => new Map((state?.games ?? []).map(g => [g.id, g])), [state])
  const trackedGames = tracked.map(id => byId.get(id)).filter((g): g is GameView => !!g)
  const toggleTrack = (id: string) => setTracked(t => (t.includes(id) ? t.filter(x => x !== id) : [...t, id].slice(-20)))
  const gameLabel = (id: string) => { const g = byId.get(id); return g ? `${g.away.abbr} @ ${g.home.abbr}` : 'game' }

  const day = state ? new Date(`${state.day}T12:00:00`).toLocaleDateString([], { weekday: 'short', month: 'short', day: 'numeric' }) : ''
  const counts = {
    all: state?.games.length ?? 0,
    injuries: state?.games.filter(g => g.home.lost + g.away.lost >= 15).length ?? 0,
    close: state?.games.filter(g => Math.abs(g.pHome - 0.5) <= 0.1).length ?? 0,
    moved: state?.games.filter(g => g.history.some(h => h.player && h.note !== 'baseline')).length ?? 0,
  }

  return (
    <div className="app">
      <header className="topbar">
        <div className="brand">
          <span className="ball" aria-hidden />
          <span className="word">LATE<b>SCRATCH</b></span>
        </div>
        <nav className="tabs" aria-label="Sections">
          {([['games', 'Games'], ['model', 'Model'], ['how', 'How it works']] as const).map(([v, l]) => (
            <button key={v} className={view === v ? 'on' : ''} aria-current={view === v ? 'page' : undefined} onClick={() => setView(v)}>{l}</button>
          ))}
        </nav>
        <div className="top-right">
          <div className="fmt" role="radiogroup" aria-label="Odds format">
            {([['pct', '%'], ['us', 'US'], ['dec', 'DEC']] as const).map(([f, l]) => (
              <button key={f} role="radio" aria-checked={fmt === f} className={fmt === f ? 'on' : ''} onClick={() => setFmt(f)}>{l}</button>
            ))}
          </div>
          <span className={`pill ${SNAPSHOT ? 'snap' : connected ? 'live' : 'off'}`}>
            {SNAPSHOT ? 'Snapshot' : connected ? 'Live' : 'Offline'}
          </span>
        </div>
      </header>

      {SNAPSHOT && state && (
        <div className="banner">
          <b>Frozen demo</b> from {new Date(state.now).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })}. The live version runs a .NET API that polls injury feeds.{' '}
          <a href="https://github.com/jaysonad/nba-predictor" target="_blank" rel="noopener noreferrer">See the code →</a>
        </div>
      )}
      {error && <div className="banner bad">Can't reach the data ({error}).</div>}

      {view === 'games' ? (
        <main className="layout">
          <section className="board">
            <div className="board-head">
              <div>
                <h1>NBA · {day}</h1>
                <p className="muted">Win chances that re-price the moment injury news breaks.</p>
              </div>
              <label className="search">
                <span className="sr">Search teams</span>
                <input type="search" placeholder="Search teams" value={query} maxLength={40}
                  onChange={e => setQuery(e.target.value.slice(0, 40))} />
              </label>
            </div>
            <div className="toolbar">
              <div className="chips">
                {([['all', 'All games'], ['injuries', 'Injury hit'], ['close', 'Coin flips'], ['moved', 'Moved by news']] as const).map(([f, l]) => (
                  <button key={f} className={`chip ${filter === f ? 'on' : ''}`} onClick={() => setFilter(f)}>
                    {l} <span className="count">{counts[f]}</span>
                  </button>
                ))}
              </div>
              <label className="sort">
                Sort
                <select value={sort} onChange={e => setSort(e.target.value as Sort)}>
                  <option value="time">Tip-off</option>
                  <option value="fav">Biggest favourite</option>
                  <option value="close">Closest</option>
                </select>
              </label>
            </div>

            {!state && !error && <div className="skeleton" />}
            {state && games.length === 0 && <p className="hint pad">No games match.</p>}
            <div className="games">
              {games.map(g => (
                <GameRow key={g.id} g={g} fmt={fmt} coef={coef} open={open === g.id} tracked={tracked.includes(g.id)}
                  flash={flash.has(g.id)} onToggle={() => setOpen(o => (o === g.id ? null : g.id))} onTrack={() => toggleTrack(g.id)} />
              ))}
            </div>
          </section>

          <aside className="rail">
            <Tracker games={trackedGames} fmt={fmt} onOpen={id => setOpen(id)} onRemove={toggleTrack} />
            {state && <Activity reactions={state.reactions} feed={state.feed} now={now} gameLabel={gameLabel} />}
            {state && (
              <section className="card sources">
                <h3>Feeds</h3>
                <ul>
                  {state.sources.map(s => (
                    <li key={s.name} className={!s.enabled ? 'off' : s.lastError ? 'bad' : 'ok'}>
                      <i /> {s.name === 'nba_report' ? 'NBA injury report' : s.name === 'x' ? 'X API' : s.name.toUpperCase()}
                      <span className="muted">{!s.enabled ? 'add token' : s.lastError ? 'error' : `${s.lastCount} items`}</span>
                    </li>
                  ))}
                </ul>
              </section>
            )}
          </aside>
        </main>
      ) : view === 'model' ? <ModelView m={metrics} /> : <HowView />}

      <footer className="foot">
        Odds are fair model prices for learning and analysis. This is not betting advice. Data comes from stats.nba.com, ESPN and the NBA's official injury report.
      </footer>
    </div>
  )
}
