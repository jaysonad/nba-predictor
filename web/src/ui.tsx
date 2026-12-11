import type { CSSProperties } from 'react'
import { team } from './teams'
import type { Status } from './types'

export const SOURCE_LABEL: Record<string, string> = { espn: 'ESPN', nba_report: 'NBA', x: 'X', manual: 'TEST' }
export const STATUS_LABEL: Record<Status, string> = {
  out: 'Out', doubtful: 'Doubtful', questionable: 'Questionable', probable: 'Probable', available: 'Available',
}
export const STATUS_SHORT: Record<Status, string> = { out: 'OUT', doubtful: 'D', questionable: 'Q', probable: 'P', available: 'IN' }

/** Only https links from outside feeds become clickable. Anything else is shown as plain text. */
export const safeHref = (u: string | null | undefined) => {
  if (!u) return undefined
  try {
    const url = new URL(u)
    return url.protocol === 'https:' ? url.href : undefined
  } catch {
    return undefined
  }
}

export function relTime(iso: string, now: number) {
  const s = Math.max(0, Math.round((now - new Date(iso).getTime()) / 1000))
  if (s < 60) return `${s}s`
  if (s < 3600) return `${Math.round(s / 60)}m`
  if (s < 86400) return `${Math.round(s / 3600)}h`
  return `${Math.round(s / 86400)}d`
}

export const clock = (iso: string) => new Date(iso).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })

/** CSS custom properties carrying a team's colours (set through the DOM, so CSP-safe). */
export const teamVars = (abbr: string) => {
  const t = team(abbr)
  return { '--c1': t.c1, '--c2': t.c2 } as CSSProperties
}

export function TeamBadge({ abbr, size = 'md' }: { abbr: string; size?: 'sm' | 'md' | 'lg' }) {
  return (
    <span className={`badge badge-${size}`} style={teamVars(abbr)} aria-hidden>
      {abbr}
    </span>
  )
}

export function StatusTag({ status }: { status: Status }) {
  return <span className={`tag tag-${status}`}>{STATUS_SHORT[status]}</span>
}

export function SourceTag({ source }: { source: string }) {
  return <span className={`src src-${source}`}>{SOURCE_LABEL[source] ?? source.slice(0, 6)}</span>
}
