import { useEffect, useRef, useState } from 'react'
import { GameCard, ModelStrip, Reactions, Sources, Wire } from './components'
import { SNAPSHOT, useLive } from './useLive'

export default function App() {
  const { state, metrics, error, connected } = useLive()
  const [tick, setNow] = useState(() => Date.now())
  // in the snapshot, "x minutes ago" is measured from when the snapshot was taken
  const now = SNAPSHOT && state ? Date.parse(state.now) : tick
  const [flash, setFlash] = useState<Set<string>>(new Set())
  const lastReaction = useRef<number | null>(null)

  useEffect(() => {
    const t = window.setInterval(() => setNow(Date.now()), 5000)
    return () => window.clearInterval(t)
  }, [])

  // briefly highlight games a brand-new reaction just moved
  useEffect(() => {
    const top = state?.reactions[0]
    if (!top) return
    const prev = lastReaction.current
    lastReaction.current = top.id
    if (prev === null || top.id <= prev) return
    setFlash(new Set(state!.reactions.filter(r => r.id > prev).map(r => r.gameId)))
    const t = window.setTimeout(() => setFlash(new Set()), 2500)
    return () => window.clearTimeout(t)
  }, [state])

  const day = state
    ? new Date(`${state.day}T12:00:00`).toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' })
    : ''

  return (
    <div className="page">
      <header className="masthead">
        <div>
          <p className="eyebrow">NBA win probability · reacts to injury news</p>
          <h1>Late <span>Scratch</span></h1>
        </div>
        <div className="mast-right">
          <p className="date">{day}</p>
          {state && <Sources list={state.sources} connected={connected} snapshot={SNAPSHOT} />}
        </div>
      </header>

      {SNAPSHOT && state && (
        <p className="snapshot">
          <b>Snapshot</b> taken {new Date(state.now).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })}.
          The live version runs a .NET API that polls injury feeds; this web copy is frozen.{' '}
          <a href="https://github.com/jaysonad/nba-predictor" target="_blank" rel="noopener noreferrer">Code and setup on GitHub</a>
        </p>
      )}

      {error && <p className="error">Can't reach the API ({error}). Is the .NET API running on port 5080?</p>}

      <main className="layout">
        <section>
          <h2 className="section-title">Tonight <small>{state?.games.length ?? 0} games</small></h2>
          {state && state.games.length === 0 && <p className="empty">No games on the schedule today.</p>}
          <div className="games">
            {state?.games.map(g => <GameCard key={g.id} g={g} flash={flash.has(g.id)} />)}
          </div>
          <ModelStrip m={metrics} />
        </section>

        <aside className="rail">
          <h2 className="section-title">Moves <small>news → new odds</small></h2>
          {state && <Reactions items={state.reactions} now={now} />}
          <h2 className="section-title">The wire <small>latest items, every source</small></h2>
          {state && <Wire items={state.feed} now={now} />}
        </aside>
      </main>

      <footer className="foot">
        For learning and analysis only. Not betting advice. Data: stats.nba.com, ESPN, the NBA's official injury report.
      </footer>
    </div>
  )
}
