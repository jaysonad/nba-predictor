import { useEffect, useState } from 'react'
import type { LiveState, Metrics } from './types'

/**
 * Where the .NET API lives. Empty = same origin (local dev / API serving the page).
 * Only an https origin is accepted for a remote API.
 */
function apiBase(): string {
  const raw = (import.meta.env.VITE_API_BASE ?? '').trim()
  if (!raw) return ''
  try {
    const u = new URL(raw)
    return u.protocol === 'https:' ? u.origin : ''
  } catch {
    return ''
  }
}
const API = apiBase()
/** Built with VITE_SNAPSHOT=1: only ever show the frozen export. */
const SNAPSHOT_ONLY = import.meta.env.VITE_SNAPSHOT === '1'
/** If the live API can't be reached, fall back to the frozen export instead of an error. */
const FALLBACK = import.meta.env.VITE_SNAPSHOT_FALLBACK === '1'

export type Mode = 'live' | 'snapshot'

async function getJson<T>(url: string): Promise<T> {
  const r = await fetch(url, { headers: { Accept: 'application/json' }, credentials: 'omit' })
  if (!r.ok) throw new Error(`${r.status}`)
  return r.json() as Promise<T>
}

/** Live state: refetched the moment the API pushes a "changed" server-sent event (plus a slow safety poll). */
export function useLive() {
  const [state, setState] = useState<LiveState | null>(null)
  const [metrics, setMetrics] = useState<Metrics | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [connected, setConnected] = useState(false)
  const [mode, setMode] = useState<Mode>(SNAPSHOT_ONLY ? 'snapshot' : 'live')

  useEffect(() => {
    let alive = true
    const loadSnapshot = () => {
      setMode('snapshot')
      getJson<LiveState>('./snapshot/state.json').then(s => alive && setState(s)).catch(e => alive && setError(String(e.message ?? e)))
      getJson<Metrics>('./snapshot/metrics.json').then(m => alive && setMetrics(m)).catch(() => {})
    }
    if (SNAPSHOT_ONLY) { loadSnapshot(); return () => { alive = false } }

    let es: EventSource | null = null
    let poll = 0
    let gotLive = false
    const load = () =>
      getJson<LiveState>(`${API}/api/state`)
        .then(s => { if (alive) { gotLive = true; setMode('live'); setState(s); setError(null) } })
        .catch(e => {
          if (!alive) return
          if (FALLBACK && !gotLive) { loadSnapshot(); cleanup() } else setError(String(e.message ?? e))
        })
    const cleanup = () => { es?.close(); window.clearInterval(poll) }

    load()
    getJson<Metrics>(`${API}/api/metrics`).then(m => alive && setMetrics(m)).catch(() => {})
    es = new EventSource(`${API}/api/stream`)
    es.addEventListener('hello', () => setConnected(true))
    es.addEventListener('changed', load)
    es.onerror = () => setConnected(false)
    poll = window.setInterval(load, 60_000)
    return () => { alive = false; cleanup() }
  }, [])

  return { state, metrics, error, connected, mode }
}
