/** What lane assignment needs to know about a block: where it starts and ends (exclusive), in week indexes. */
export interface LaneInput {
  id: string
  start: number
  end: number
}

export interface LaneLayout {
  /** The lane (0 is the top) of each brew. */
  lanes: Map<string, number>
  /** How many lanes the row needs. Always at least 1, so an empty row keeps its height. */
  laneCount: number
}

/**
 * Stacks overlapping brews into sub-lanes so every one stays visible and clickable (UI Design, section 4.1, U1).
 * Each brew takes the first lane that is free when it starts, so brews that do not overlap share lane 0 and the row
 * only grows when there is a real overlap. The order is by start, then by id, so the layout does not jump around.
 */
export function assignLanes(brews: LaneInput[]): LaneLayout {
  const ordered = [...brews].sort((a, b) => a.start - b.start || a.id.localeCompare(b.id))
  const laneEnds: number[] = []
  const lanes = new Map<string, number>()
  for (const brew of ordered) {
    let lane = laneEnds.findIndex((end) => end <= brew.start)
    if (lane === -1) {
      lane = laneEnds.length
      laneEnds.push(brew.end)
    } else {
      laneEnds[lane] = brew.end
    }
    lanes.set(brew.id, lane)
  }
  return { lanes, laneCount: Math.max(1, laneEnds.length) }
}

/** Ids of the brews in a list that overlap at least one other (for the warning outline and the toolbar count). */
export function overlappingIds(brews: LaneInput[]): Set<string> {
  const result = new Set<string>()
  const ordered = [...brews].sort((a, b) => a.start - b.start || a.id.localeCompare(b.id))
  for (let i = 0; i < ordered.length; i++) {
    for (let j = i + 1; j < ordered.length && ordered[j].start < ordered[i].end; j++) {
      result.add(ordered[i].id)
      result.add(ordered[j].id)
    }
  }
  return result
}
