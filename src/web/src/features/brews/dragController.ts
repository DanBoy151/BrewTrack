/**
 * The pointer state machine behind every drag on the calendar (UI Design, section 5.2).
 *
 * It knows nothing about Vue, the DOM or brews. It is told where the pointer is, asks a geometry callback which week
 * and row that is, and reports a preview while dragging and a result when the pointer is released. Weeks are indexes
 * into the visible range, so the same controller drives moving, resizing from either edge, dragging across empty
 * cells to create, and dragging an unscheduled brew onto the grid.
 */

export type PointerKind = 'mouse' | 'touch' | 'pen'

export type DragMode = 'move' | 'resize-start' | 'resize-end' | 'create' | 'place'

/** Where a block sits when the drag starts. `place` and `create` have no original block. */
export interface DragOrigin {
  /** Index of the row (fermenter) the block is in. */
  row: number
  /** First week index and length in weeks. For `create`, the cell that was pressed, with a length of 1. */
  start: number
  duration: number
}

/** What the pointer is over, or null when it is outside the grid. */
export interface Cell {
  week: number
  row: number | null
}

export interface Preview {
  row: number
  start: number
  duration: number
}

export interface DragOptions {
  /** How far the pointer must move before a mouse or pen press becomes a drag (UI Design: 4 px). */
  thresholdPx?: number
  /** How long a finger must be held before a block can be dragged (UI Design, U5: 300 ms). */
  longPressMs?: number
  /** Where the pointer is in the grid. Returns the week index, clamped to the visible weeks, and the row. */
  cellAt: (x: number, y: number) => Cell | null
  onLift?: () => void
  onPreview?: (preview: Preview) => void
  /** The pointer was released over a valid cell with a changed result. */
  onCommit?: (result: Preview, mode: DragMode) => void
  /** Pressed and released without moving: a click or a tap. */
  onSelect?: () => void
  /** Escape, a release outside the grid, a scroll gesture, or a drop that changed nothing. */
  onCancel?: (reason: 'escape' | 'outside' | 'scroll' | 'unchanged') => void
  /** Injectable so tests can run the long press without waiting. */
  setTimer?: (callback: () => void, ms: number) => unknown
  clearTimer?: (handle: unknown) => void
}

export type DragState = 'idle' | 'pressed' | 'lifted' | 'dragging'

export class DragController {
  state: DragState = 'idle'
  preview: Preview | null = null

  private readonly threshold: number
  private readonly longPressMs: number
  private readonly setTimer: (callback: () => void, ms: number) => unknown
  private readonly clearTimer: (handle: unknown) => void

  private mode: DragMode = 'move'
  private pointer: PointerKind = 'mouse'
  private origin: DragOrigin = { row: 0, start: 0, duration: 1 }
  private downX = 0
  private downY = 0
  private grabbedWeek = 0
  private timer: unknown = null

  private readonly options: DragOptions

  constructor(options: DragOptions) {
    this.options = options
    this.threshold = options.thresholdPx ?? 4
    this.longPressMs = options.longPressMs ?? 300
    this.setTimer = options.setTimer ?? ((cb, ms) => setTimeout(cb, ms))
    this.clearTimer = options.clearTimer ?? ((h) => clearTimeout(h as ReturnType<typeof setTimeout>))
  }

  get active(): boolean {
    return this.state !== 'idle'
  }

  pointerDown(init: { pointer: PointerKind; x: number; y: number; mode: DragMode; origin: DragOrigin }): void {
    this.reset()
    this.mode = init.mode
    this.pointer = init.pointer
    this.origin = init.origin
    this.downX = init.x
    this.downY = init.y
    // Remember which week of the block was grabbed, so a block does not jump to put its left edge under the pointer.
    this.grabbedWeek = this.options.cellAt(init.x, init.y)?.week ?? init.origin.start
    this.state = 'pressed'

    const isResize = init.mode === 'resize-start' || init.mode === 'resize-end'
    if (init.pointer === 'touch') {
      if (isResize) {
        // Handles are the only touch target for resizing, so they start at once.
        this.beginDrag(init.x, init.y)
      } else {
        this.timer = this.setTimer(() => {
          this.timer = null
          if (this.state === 'pressed') {
            this.state = 'lifted'
            this.options.onLift?.()
          }
        }, this.longPressMs)
      }
    }
  }

  pointerMove(x: number, y: number): void {
    if (this.state === 'idle') return
    const moved = Math.hypot(x - this.downX, y - this.downY)

    if (this.state === 'pressed') {
      if (this.pointer === 'touch') {
        // A finger that moves before the hold has finished is scrolling the calendar, not moving a brew.
        if (moved > this.threshold) this.abort('scroll')
        return
      }
      if (moved <= this.threshold) return
      this.beginDrag(x, y)   // reports the first preview itself
      return
    }
    if (this.state === 'lifted') {
      this.beginDrag(x, y)
      return
    }
    this.update(x, y)
  }

  pointerUp(x: number, y: number): void {
    if (this.state === 'idle') return
    const was = this.state
    this.clear()

    if (was === 'pressed' || was === 'lifted') {
      this.state = 'idle'
      // Released without moving. A lifted block that never moved is a tap too.
      this.options.onSelect?.()
      return
    }

    const cell = this.options.cellAt(x, y)
    const result = this.preview
    this.state = 'idle'
    this.preview = null
    if (!cell || cell.row === null || !result) {
      this.options.onCancel?.('outside')
      return
    }
    if (this.unchanged(result)) {
      this.options.onCancel?.('unchanged')
      return
    }
    this.options.onCommit?.(result, this.mode)
  }

  /** Escape: abandon the drag and leave everything as it was. */
  cancel(): void {
    if (this.state === 'idle') return
    this.abort('escape')
  }

  /** The browser took the pointer (for example to scroll). Same as a scroll gesture. */
  pointerCancel(): void {
    if (this.state === 'idle') return
    this.abort('scroll')
  }

  // ---- internals ------------------------------------------------------------------------------------------------

  private beginDrag(x: number, y: number): void {
    this.state = 'dragging'
    this.update(x, y)
  }

  private update(x: number, y: number): void {
    const cell = this.options.cellAt(x, y)
    if (!cell) {
      // Outside the grid: keep showing the last preview, but a release here cancels.
      return
    }
    const next = this.compute(cell)
    if (!next) return
    this.preview = next
    this.options.onPreview?.(next)
  }

  private compute(cell: Cell): Preview | null {
    const { origin } = this
    const end = origin.start + origin.duration   // exclusive
    switch (this.mode) {
      case 'move': {
        const start = origin.start + (cell.week - this.grabbedWeek)
        return { row: cell.row ?? origin.row, start, duration: origin.duration }
      }
      case 'place': {
        // An unscheduled brew is placed with its first week under the pointer.
        return { row: cell.row ?? origin.row, start: cell.week, duration: origin.duration }
      }
      case 'resize-end':
        return { row: origin.row, start: origin.start, duration: Math.max(1, cell.week - origin.start + 1) }
      case 'resize-start': {
        // The left handle keeps the end week fixed and never lets the block shrink below one week.
        const start = Math.min(cell.week, end - 1)
        return { row: origin.row, start, duration: end - start }
      }
      case 'create': {
        const first = Math.min(origin.start, cell.week)
        const last = Math.max(origin.start, cell.week)
        return { row: origin.row, start: first, duration: last - first + 1 }
      }
    }
  }

  private unchanged(result: Preview): boolean {
    if (this.mode === 'create' || this.mode === 'place') return false
    return result.row === this.origin.row && result.start === this.origin.start && result.duration === this.origin.duration
  }

  private abort(reason: 'escape' | 'scroll'): void {
    this.clear()
    this.state = 'idle'
    this.preview = null
    this.options.onCancel?.(reason)
  }

  private clear(): void {
    if (this.timer !== null) {
      this.clearTimer(this.timer)
      this.timer = null
    }
  }

  private reset(): void {
    this.clear()
    this.state = 'idle'
    this.preview = null
  }
}
