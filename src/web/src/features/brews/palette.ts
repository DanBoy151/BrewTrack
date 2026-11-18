/** The 12-colour starting palette (UI Design, section 14). The server picks the next one for a new brew. */
export const PALETTE = [
  '#E9A23B', '#F2D45C', '#7DB87F', '#4FA3A5', '#3F6BB5', '#D987A8',
  '#D9772B', '#A63D2F', '#5B3A2E', '#8A8F98', '#7B5EA7', '#C9B79C',
] as const

/** The palette colour used least so far, earliest on a tie. Mirrors what the server does when a brew is created without a colour. */
export function nextPaletteColour(inUse: string[]): string {
  const counts = new Map<string, number>(PALETTE.map((c) => [c, 0]))
  for (const colour of inUse) {
    const key = PALETTE.find((c) => c.toLowerCase() === colour.toLowerCase())
    if (key) counts.set(key, (counts.get(key) ?? 0) + 1)
  }
  return [...PALETTE].sort((a, b) => (counts.get(a) ?? 0) - (counts.get(b) ?? 0))[0]
}
