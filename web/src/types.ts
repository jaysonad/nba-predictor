export type Status = 'out' | 'doubtful' | 'questionable' | 'probable' | 'available'

export interface Missing { name: string; status: Status; eloLost: number; eloShift: number }

export interface RosterPlayer { name: string; status: Status; eloShift: number; mpg: number }

export interface Side { abbr: string; elo: number; lost: number; score: number; missing: Missing[]; roster?: RosterPlayer[] }

export interface HistoryPoint {
  time: string; p: number; note: string | null
  source: string | null; player: string | null; status: Status | null
}

export interface GameView {
  id: string; start: string; state: 'pre' | 'in' | 'post'; detail: string
  home: Side; away: Side; pHome: number; history: HistoryPoint[]
}

export interface FeedItem {
  id: number; source: string; player: string; team: string | null; status: Status
  text: string | null; url: string | null; sourceTime: string; seenTime: string; applied: number
}

export interface Reaction {
  id: number; gameId: string; before: number; after: number
  sourceTime: string; seenTime: string; recomputedTime: string; reactMs: number
  source: string; player: string; status: Status; team: string | null
}

export interface SourceHealth {
  name: string; enabled: boolean; lastOk: string | null; lastError: string | null; lastCount: number; lastFetchMs: number
}

export interface LiveState {
  now: string; day: string; eloCoef?: number; games: GameView[]; feed: FeedItem[]; reactions: Reaction[]; sources: SourceHealth[]
}

export interface Scores { games: number; logLoss: number; brier: number; accuracy: number }

export interface Metrics {
  trainSeasons: string; testSeasons: string
  test: { alwaysHome: Scores; elo: Scores; logistic: Scores }
  perSeason: Record<string, Scores>
}
