import { beforeEach, describe, expect, it, vi } from 'vitest'
import { DragController, type Cell, type DragMode, type DragOrigin, type PointerKind, type Preview } from './dragController'

/** A grid of 12 week columns, 50 px wide starting at x=100, and three rows 60 px tall starting at y=0. */
function cellAt(x: number, y: number): Cell | null {
  const week = Math.floor((x - 100) / 50)
  const row = Math.floor(y / 60)
  if (y < 0 || y >= 180) return null   // above or below the grid
  return { week: Math.min(Math.max(week, 0), 11), row: row >= 0 && row < 3 ? row : null }
}

/** Pixel position of the middle of a cell. */
const at = (week: number, row: number): [number, number] => [100 + week * 50 + 25, row * 60 + 30]

class Harness {
  timers: { callback: () => void; ms: number; id: number; cleared: boolean }[] = []
  previews: Preview[] = []
  commits: { result: Preview; mode: DragMode }[] = []
  cancels: string[] = []
  selects = 0
  lifts = 0
  controller: DragController

  constructor() {
    this.controller = new DragController({
      cellAt,
      onLift: () => this.lifts++,
      onPreview: (p) => this.previews.push(p),
      onCommit: (result, mode) => this.commits.push({ result, mode }),
      onSelect: () => this.selects++,
      onCancel: (reason) => this.cancels.push(reason),
      setTimer: (callback, ms) => {
        const id = this.timers.length
        this.timers.push({ callback, ms, id, cleared: false })
        return id
      },
      clearTimer: (id) => {
        this.timers[id as number].cleared = true
      },
    })
  }

  /** Runs the pending long press, as if 300 ms had passed. */
  holdLongEnough() {
    const timer = this.timers.find((t) => !t.cleared)
    timer?.callback()
  }

  down(pointer: PointerKind, mode: DragMode, origin: DragOrigin, x?: number, y?: number) {
    const [px, py] = x === undefined ? at(origin.start, origin.row) : [x, y!]
    this.controller.pointerDown({ pointer, x: px, y: py, mode, origin })
  }
}

let h: Harness
const ORIGIN: DragOrigin = { row: 0, start: 2, duration: 3 }   // weeks 2, 3, 4 in the first row

beforeEach(() => {
  h = new Harness()
})

describe('mouse and pen', () => {
  it.each<PointerKind>(['mouse', 'pen'])('%s: a press that does not move is a click, not a drag', (pointer) => {
    h.down(pointer, 'move', ORIGIN)
    h.controller.pointerMove(at(2, 0)[0] + 3, at(2, 0)[1])   // within the 4 px threshold
    h.controller.pointerUp(...at(2, 0))

    expect(h.selects).toBe(1)
    expect(h.commits).toEqual([])
    expect(h.previews).toEqual([])
    expect(h.controller.state).toBe('idle')
  })

  it('starts dragging only after moving more than 4 px', () => {
    h.down('mouse', 'move', ORIGIN)
    const [x, y] = at(2, 0)

    h.controller.pointerMove(x + 4, y)
    expect(h.controller.state).toBe('pressed')
    h.controller.pointerMove(x + 5, y)
    expect(h.controller.state).toBe('dragging')
  })

  it('does not wait for a long press', () => {
    h.down('mouse', 'move', ORIGIN)

    expect(h.timers).toEqual([])
  })

  it('moving snaps to whole weeks and the row under the pointer, keeping the grabbed point', () => {
    // Grab the second week of the block (week 3), drop with the pointer over week 6 in row 2.
    h.down('mouse', 'move', ORIGIN, ...at(3, 0))
    h.controller.pointerMove(...at(5, 1))
    h.controller.pointerMove(...at(6, 2))
    h.controller.pointerUp(...at(6, 2))

    expect(h.previews.at(-1)).toEqual({ row: 2, start: 5, duration: 3 })   // moved by +3 weeks
    expect(h.commits).toEqual([{ result: { row: 2, start: 5, duration: 3 }, mode: 'move' }])
  })

  it('a move that ends where it began changes nothing', () => {
    h.down('mouse', 'move', ORIGIN, ...at(3, 0))
    h.controller.pointerMove(...at(6, 1))
    h.controller.pointerMove(...at(3, 0))
    h.controller.pointerUp(...at(3, 0))

    expect(h.commits).toEqual([])
    expect(h.cancels).toEqual(['unchanged'])
  })

  it('dropping outside the grid cancels', () => {
    h.down('mouse', 'move', ORIGIN)
    h.controller.pointerMove(...at(6, 1))
    h.controller.pointerUp(400, 500)   // below the last row

    expect(h.commits).toEqual([])
    expect(h.cancels).toEqual(['outside'])
    expect(h.controller.state).toBe('idle')
  })

  it('Escape cancels a drag in progress and nothing is committed afterwards', () => {
    h.down('mouse', 'move', ORIGIN)
    h.controller.pointerMove(...at(6, 1))
    h.controller.cancel()
    h.controller.pointerUp(...at(6, 1))

    expect(h.cancels).toEqual(['escape'])
    expect(h.commits).toEqual([])
    expect(h.controller.preview).toBeNull()
  })

  it('Escape does nothing when idle', () => {
    h.controller.cancel()

    expect(h.cancels).toEqual([])
  })

  it('a block can be partly dragged beyond the first column (the start index goes negative)', () => {
    h.down('mouse', 'move', ORIGIN, ...at(2, 0))
    h.controller.pointerMove(...at(0, 0))
    h.controller.pointerMove(30, at(0, 0)[1])   // left of the grid: clamped to week 0

    expect(h.previews.at(-1)).toEqual({ row: 0, start: 0, duration: 3 })
  })
})

describe('touch', () => {
  it('a quick tap selects, and no long press fires', () => {
    h.down('touch', 'move', ORIGIN)
    h.controller.pointerUp(...at(2, 0))

    expect(h.selects).toBe(1)
    expect(h.timers[0].cleared).toBe(true)
    expect(h.lifts).toBe(0)
  })

  it('arms a 300 ms hold', () => {
    h.down('touch', 'move', ORIGIN)

    expect(h.timers).toHaveLength(1)
    expect(h.timers[0].ms).toBe(300)
  })

  it('a finger that moves before the hold has finished is scrolling, so the brew is not moved', () => {
    h.down('touch', 'move', ORIGIN)
    h.controller.pointerMove(...at(5, 0))
    h.controller.pointerUp(...at(5, 0))

    expect(h.cancels).toEqual(['scroll'])
    expect(h.commits).toEqual([])
    expect(h.selects).toBe(0)
    expect(h.timers[0].cleared).toBe(true)
  })

  it('after the hold the block lifts and the next move drags it', () => {
    h.down('touch', 'move', ORIGIN, ...at(2, 0))
    h.holdLongEnough()
    expect(h.controller.state).toBe('lifted')
    expect(h.lifts).toBe(1)

    h.controller.pointerMove(...at(4, 1))
    h.controller.pointerUp(...at(4, 1))

    expect(h.commits).toEqual([{ result: { row: 1, start: 4, duration: 3 }, mode: 'move' }])
  })

  it('a held block that is released without moving is a tap', () => {
    h.down('touch', 'move', ORIGIN)
    h.holdLongEnough()
    h.controller.pointerUp(...at(2, 0))

    expect(h.selects).toBe(1)
    expect(h.commits).toEqual([])
  })

  it('a resize handle starts at once, without a hold', () => {
    h.down('touch', 'resize-end', ORIGIN, ...at(4, 0))

    expect(h.timers).toEqual([])
    expect(h.controller.state).toBe('dragging')
  })

  it('the browser taking the pointer (for example a scroll) cancels', () => {
    h.down('touch', 'move', ORIGIN)
    h.holdLongEnough()
    h.controller.pointerMove(...at(4, 0))
    h.controller.pointerCancel()

    expect(h.cancels).toEqual(['scroll'])
    expect(h.controller.state).toBe('idle')
  })
})

describe('resizing', () => {
  it('the right handle changes the duration only', () => {
    h.down('mouse', 'resize-end', ORIGIN, ...at(4, 0))
    h.controller.pointerMove(...at(7, 0))
    h.controller.pointerUp(...at(7, 0))

    expect(h.commits).toEqual([{ result: { row: 0, start: 2, duration: 6 }, mode: 'resize-end' }])
  })

  it('the right handle cannot make the block shorter than one week', () => {
    h.down('mouse', 'resize-end', ORIGIN, ...at(4, 0))
    h.controller.pointerMove(...at(0, 0))
    h.controller.pointerUp(...at(0, 0))

    expect(h.commits[0].result).toEqual({ row: 0, start: 2, duration: 1 })
  })

  it('the left handle changes the start and keeps the end week fixed', () => {
    h.down('mouse', 'resize-start', ORIGIN, ...at(2, 0))
    h.controller.pointerMove(...at(0, 0))
    h.controller.pointerUp(...at(0, 0))

    expect(h.commits[0].result).toEqual({ row: 0, start: 0, duration: 5 })   // still ends before week 5
  })

  it('the left handle cannot pass the last week of the block', () => {
    h.down('mouse', 'resize-start', ORIGIN, ...at(2, 0))
    h.controller.pointerMove(...at(9, 0))
    h.controller.pointerUp(...at(9, 0))

    expect(h.commits[0].result).toEqual({ row: 0, start: 4, duration: 1 })
  })

  it('a resize stays in its own row even if the pointer wanders into another', () => {
    h.down('mouse', 'resize-end', ORIGIN, ...at(4, 0))
    h.controller.pointerMove(...at(6, 2))
    h.controller.pointerUp(...at(6, 2))

    expect(h.commits[0].result.row).toBe(0)
  })
})

describe('creating and placing', () => {
  it('dragging across empty cells makes the dragged range the start week and duration', () => {
    h.down('mouse', 'create', { row: 1, start: 3, duration: 1 }, ...at(3, 1))
    h.controller.pointerMove(...at(6, 1))
    h.controller.pointerUp(...at(6, 1))

    expect(h.commits).toEqual([{ result: { row: 1, start: 3, duration: 4 }, mode: 'create' }])
  })

  it('works right to left too', () => {
    h.down('mouse', 'create', { row: 1, start: 6, duration: 1 }, ...at(6, 1))
    h.controller.pointerMove(...at(3, 1))
    h.controller.pointerUp(...at(3, 1))

    expect(h.commits[0].result).toEqual({ row: 1, start: 3, duration: 4 })
  })

  it('pressing an empty cell and releasing is a click (the page opens the editor there)', () => {
    h.down('mouse', 'create', { row: 1, start: 3, duration: 1 }, ...at(3, 1))
    h.controller.pointerUp(...at(3, 1))

    expect(h.selects).toBe(1)
    expect(h.commits).toEqual([])
  })

  it('placing an unscheduled brew puts its first week under the pointer, in the row under the pointer', () => {
    h.down('mouse', 'place', { row: 0, start: 0, duration: 3 }, 20, 20)
    h.controller.pointerMove(...at(5, 2))
    h.controller.pointerUp(...at(5, 2))

    expect(h.commits).toEqual([{ result: { row: 2, start: 5, duration: 3 }, mode: 'place' }])
  })

  it('placing and dropping outside the grid cancels', () => {
    h.down('mouse', 'place', { row: 0, start: 0, duration: 3 }, 20, 20)
    h.controller.pointerMove(...at(5, 2))
    h.controller.pointerUp(...at(5, 2).map((v, i) => (i === 1 ? 999 : v)) as [number, number])

    expect(h.commits).toEqual([])
    expect(h.cancels).toEqual(['outside'])
  })
})

describe('housekeeping', () => {
  it('a new press discards any half-finished one', () => {
    h.down('touch', 'move', ORIGIN)
    h.down('mouse', 'move', ORIGIN)

    expect(h.timers[0].cleared).toBe(true)
    expect(h.controller.state).toBe('pressed')
  })

  it('reports each preview change while dragging', () => {
    const spy = vi.fn()
    const controller = new DragController({ cellAt, onPreview: spy })
    controller.pointerDown({ pointer: 'mouse', x: at(2, 0)[0], y: at(2, 0)[1], mode: 'move', origin: ORIGIN })
    controller.pointerMove(...at(3, 0))
    controller.pointerMove(...at(4, 0))

    expect(spy).toHaveBeenCalledTimes(2)
    expect(spy).toHaveBeenLastCalledWith({ row: 0, start: 4, duration: 3 })
  })

  it('ignores moves and releases when idle', () => {
    h.controller.pointerMove(10, 10)
    h.controller.pointerUp(10, 10)

    expect(h.selects + h.commits.length + h.cancels.length).toBe(0)
  })
})
