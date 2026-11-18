const MINUTE = 60_000
const HOUR = 60 * MINUTE
const DAY = 24 * HOUR

function plural(n: number, word: string): string {
  return `${n} ${word}${n === 1 ? '' : 's'} ago`
}

/** "just now", "5 minutes ago", "2 hours ago". Used by the provider status banner. */
export function formatAge(from: string | Date, now: Date = new Date()): string {
  const elapsed = Math.max(0, now.getTime() - new Date(from).getTime())
  if (elapsed < MINUTE) return 'just now'
  if (elapsed < HOUR) return plural(Math.floor(elapsed / MINUTE), 'minute')
  if (elapsed < DAY) return plural(Math.floor(elapsed / HOUR), 'hour')
  return plural(Math.floor(elapsed / DAY), 'day')
}
