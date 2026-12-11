import type { Metrics, Scores } from './types'

export function ModelView({ m }: { m: Metrics | null }) {
  if (!m) return <p className="hint">Loading model numbers…</p>
  const rows: [string, Scores, string][] = [
    ['Always pick the home team', m.test.alwaysHome, 'baseline'],
    ['Elo only', m.test.elo, 'elo'],
    ['Elo + rest days (logistic)', m.test.logistic, 'ours'],
  ]
  const seasons = Object.entries(m.perSeason)
  return (
    <div className="view">
      <section className="card">
        <h2>How good is the base model?</h2>
        <p className="lede">
          Trained on {m.trainSeasons}. Scored on {m.testSeasons}, which is {m.test.logistic.games.toLocaleString()} games it never saw.
        </p>
        <div className="bars">
          {rows.map(([label, s, cls]) => (
            <div key={label} className={`bar-row ${cls}`}>
              <span className="bar-label">{label}</span>
              <span className="bar-track"><span className="bar-fill" style={{ width: `${((s.accuracy - 0.5) / 0.25) * 100}%` }} /></span>
              <span className="bar-val">{(s.accuracy * 100).toFixed(1)}%</span>
            </div>
          ))}
        </div>
        <table className="metrics">
          <thead><tr><th /><th>Accuracy</th><th>Log loss</th><th>Brier</th></tr></thead>
          <tbody>
            {rows.map(([label, s, cls]) => (
              <tr key={label} className={cls}>
                <th>{label}</th><td>{(s.accuracy * 100).toFixed(1)}%</td><td>{s.logLoss.toFixed(3)}</td><td>{s.brier.toFixed(3)}</td>
              </tr>
            ))}
          </tbody>
        </table>
        <p className="hint">Accuracy bars start at 50% (a coin flip). Lower log loss and Brier scores are better.</p>
      </section>
      <section className="card">
        <h2>Season by season</h2>
        <div className="season-grid">
          {seasons.map(([s, sc]) => (
            <div key={s} className="season">
              <span className="season-name">{s}</span>
              <span className="season-acc">{(sc.accuracy * 100).toFixed(1)}%</span>
              <span className="hint">{sc.games} games · LL {sc.logLoss.toFixed(3)}</span>
            </div>
          ))}
        </div>
      </section>
    </div>
  )
}

export function HowView() {
  const steps: [string, string][] = [
    ['13 seasons of games', 'stats.nba.com game logs feed an Elo rating with home court, margin of victory and an offseason reset.'],
    ['Rest + logistic regression', 'A hand-written logistic regression (Newton\'s method in C#) adds rest days and back-to-backs on top of Elo.'],
    ['What every player is worth', 'Half shrunk on/off net rating, half box-score value. That is scaled by minutes and by how often he has actually played, then turned into Elo.'],
    ['Injury news, three ways', 'ESPN every minute, the NBA\'s official report every 15 minutes, and the X API (filtered stream) when a token is set. No scraping.'],
    ['Instant recompute', 'A status change re-prices every game that team plays in about a millisecond and is pushed to the page over server-sent events.'],
  ]
  return (
    <div className="view">
      <section className="card">
        <h2>How it works</h2>
        <ol className="steps">
          {steps.map(([t, d], i) => (
            <li key={t}><span className="step-n">{i + 1}</span><div><b>{t}</b><p>{d}</p></div></li>
          ))}
        </ol>
      </section>
      <section className="card">
        <h2>Built secure</h2>
        <ul className="ticks">
          <li>Parameterized SQL only. Nothing is built from strings.</li>
          <li>Feed text is treated as data: parsed with regex, length-capped, rendered as text, never sent to an LLM.</li>
          <li>Only https links are clickable, with <code>noopener</code>.</li>
          <li>Loopback-only API, host filtering, strict CSP and frame-deny headers.</li>
          <li>Secrets only come from environment variables, never from the repo.</li>
          <li>Anything saved in your browser is validated before it's used again.</li>
        </ul>
      </section>
    </div>
  )
}
