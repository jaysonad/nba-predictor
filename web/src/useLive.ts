import { useEffect, useState } from 'react'
import type { LiveState, Metrics } from './types'

async function getJson<T>(url: string): Promise<T> {
  const r = await fetch(url, { headers: { Accept: 'application/json' } })
  if (!r.ok) throw new Error(`${url}: ${r.status}`)
  return r.json() as Promise<T>
}

/** Built with VITE_SNAPSHOT=1 (the Vercel demo): read a frozen export instead of the live .NET API. */
export const SNAPSHOT = import.meta.env.VITE_SNAPSHOT === '1'

/** Live state: refetched the moment the API pushes a "changed" server-sent event (plus a slow safety poll). */
export function useLive() {
  const [state, setState] = useState<LiveState | null>(null)
  const [metrics, setMetrics] = useState<Metrics | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [connected, setConnected] = useState(false)

  useEffect(() => {
    let alive = true
    if (SNAPSHOT) {
      getJson<LiveState>('./snapshot/state.json').then(s => alive && setState(s)).catch(e => alive && setError(String(e.message ?? e)))
      getJson<Metrics>('./snapshot/metrics.json').then(m => alive && setMetrics(m)).catch(() => {})
      return () => { alive = false }
    }
    const load = () =>
      getJson<LiveState>('/api/state')
        .then(s => { if (alive) { setState(s); setError(null) } })
        .catch(e => alive && setError(String(e.message ?? e)))

    load()
    getJson<Metrics>('/api/metrics').then(m => alive && setMetrics(m)).catch(() => {})

    const es = new EventSource('/api/stream')
    es.addEventListener('hello', () => setConnected(true))
    es.addEventListener('changed', load)
    es.onerror = () => setConnected(false)
    const poll = window.setInterval(load, 30_000)
    return () => { alive = false; es.close(); window.clearInterval(poll) }
  }, [])

  return { state, metrics, error, connected }
}
