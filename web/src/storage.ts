/**
 * Tiny localStorage helpers. Anything read back is treated as untrusted:
 * parse errors are swallowed and values are validated before use.
 */
export function loadList(key: string, valid: (v: string) => boolean, max = 50): string[] {
  try {
    const raw = window.localStorage.getItem(key)
    if (!raw || raw.length > 5000) return []
    const v: unknown = JSON.parse(raw)
    return Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string' && valid(x)).slice(0, max) : []
  } catch {
    return []
  }
}

export function loadChoice<T extends string>(key: string, allowed: readonly T[], fallback: T): T {
  try {
    const v = window.localStorage.getItem(key)
    return allowed.includes(v as T) ? (v as T) : fallback
  } catch {
    return fallback
  }
}

export function save(key: string, value: string | string[]) {
  try {
    window.localStorage.setItem(key, typeof value === 'string' ? value : JSON.stringify(value))
  } catch {
    /* storage full or blocked: the app works without it */
  }
}
