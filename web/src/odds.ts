import type { Status } from './types'

export type OddsFormat = 'pct' | 'us' | 'dec'

/** Chance a player suits up, by status (mirrors the server's Settings.PlayProb). */
export const PLAY_PROB: Record<Status, number> = { out: 0, doubtful: 0.2, questionable: 0.5, probable: 0.85, available: 1 }
const ELO_PER_POINT = 28

const clampP = (p: number) => Math.min(0.999, Math.max(0.001, p))
export const logit = (p: number) => Math.log(clampP(p) / (1 - clampP(p)))
export const sigmoid = (z: number) => 1 / (1 + Math.exp(-z))

/** Fair (no-vig) American odds for a win probability. */
export function american(p: number): string {
  const q = clampP(p)
  const v = q >= 0.5 ? -Math.round((100 * q) / (1 - q)) : Math.round((100 * (1 - q)) / q)
  return v > 0 ? `+${v}` : `${v}`
}

export const decimal = (p: number) => (1 / clampP(p)).toFixed(2)

export function formatOdds(p: number, f: OddsFormat): string {
  if (f === 'us') return american(p)
  if (f === 'dec') return decimal(p)
  return `${Math.round(p * 100)}%`
}

/** Point spread implied by the model for the home side (negative = home favoured), to the nearest half point. */
export function homeSpread(pHome: number, eloCoefPer100: number): string {
  const points = (logit(pHome) * 100) / (eloCoefPer100 * ELO_PER_POINT)
  const s = -Math.round(points * 2) / 2
  if (s === 0) return 'PK'
  return s > 0 ? `+${s}` : `${s}`
}

/**
 * What-if: shift a probability by changing players' statuses, entirely in the browser.
 * Each player costs eloShift * (1 - P(plays)); the model's Elo coefficient turns Elo into log-odds.
 */
export function whatIf(
  pHome: number,
  eloCoefPer100: number,
  home: { eloShift: number; from: Status; to: Status }[],
  away: { eloShift: number; from: Status; to: Status }[],
): number {
  const delta = (list: typeof home) =>
    list.reduce((s, x) => s + x.eloShift * ((1 - PLAY_PROB[x.to]) - (1 - PLAY_PROB[x.from])), 0)
  const eloSwing = delta(away) - delta(home) // home gains when away loses more
  return sigmoid(logit(pHome) + (eloCoefPer100 * eloSwing) / 100)
}
