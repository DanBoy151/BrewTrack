/** What kind of pointer started a drag. Touch and pen must hold first, so a swipe still scrolls the page. */
export type PointerKind = 'mouse' | 'touch' | 'pen'

export type DragPhase = 'idle' | 'pending' | 'dragging'

export interface DragState {
  phase: DragPhase
  /** The fill being dragged. */
  fillId: string | null
  /** The tap under the pointer, if any. */
  overTapId: string | null
  x: number
  y: number
}

export interface KegDragOptions {
  /** Which tap is at a screen position, or null. The page answers this from the DOM, tests answer it directly. */
  hitTest: (x: number, y: number) => string | null
  /** A drop on a tap. */
  onDrop: (fillId: string, tapId: string) => void
  /** Called whenever the state changes, so the page can draw the ghost and highlight the target. */
  onChange?: (state: DragState) => void
}

/** Pixels the pointer must travel before a mouse drag starts, so an ordinary click is never taken for a drag. */
export const MOUSE_THRESHOLD_PX = 4
/** How long touch and pen must be held before the drag lifts (UI Design, section 7). */
export const HOLD_MS = 300
/** Movement during the hold that means the user is scrolling, not dragging. */
export const SCROLL_SLOP_PX = 8

/**
 * A drag of a keg onto a tap, as a small state machine with no framework in it (the same approach as the calendar's
 * DragController). Mouse: a drag starts after a few pixels of movement. Touch and pen: it starts after holding for 300 ms,
 * and moving before that cancels it so the page scrolls instead. Escape cancels. Dropping anywhere that is not a tap cancels.
 */
export class KegDragController {
  private state: DragState = { phase: 'idle', fillId: null, overTapId: null, x: 0, y: 0 }
  private origin = { x: 0, y: 0 }
  private kind: PointerKind = 'mouse'
  private timer: ReturnType<typeof setTimeout> | null = null

  private readonly options: KegDragOptions

  constructor(options: KegDragOptions) {
    this.options = options
  }

  get current(): DragState {
    return { ...this.state }
  }

  get dragging(): boolean {
    return this.state.phase === 'dragging'
  }

  pointerDown(fillId: string, x: number, y: number, kind: PointerKind): void {
    this.reset()
    this.kind = kind
    this.origin = { x, y }
    this.set({ phase: 'pending', fillId, overTapId: null, x, y })
    if (kind !== 'mouse') this.timer = setTimeout(() => this.lift(), HOLD_MS)
  }

  pointerMove(x: number, y: number): void {
    if (this.state.phase === 'idle') return
    const distance = Math.hypot(x - this.origin.x, y - this.origin.y)
    if (this.state.phase === 'pending') {
      if (this.kind === 'mouse') {
        if (distance < MOUSE_THRESHOLD_PX) return
        this.lift(x, y)
        return
      }
      // Touch or pen, still holding: a swipe means the user is scrolling.
      if (distance > SCROLL_SLOP_PX) this.reset()
      return
    }
    this.set({ ...this.state, x, y, overTapId: this.options.hitTest(x, y) })
  }

  /** Ends the gesture. Returns true when it was a drop on a tap. */
  pointerUp(x: number, y: number): boolean {
    if (this.state.phase !== 'dragging') {
      this.reset()
      return false
    }
    const tapId = this.options.hitTest(x, y)
    const fillId = this.state.fillId
    this.reset()
    if (tapId && fillId) {
      this.options.onDrop(fillId, tapId)
      return true
    }
    return false
  }

  cancel(): void {
    this.reset()
  }

  private lift(x = this.origin.x, y = this.origin.y): void {
    this.clearTimer()
    this.set({ phase: 'dragging', fillId: this.state.fillId, overTapId: this.options.hitTest(x, y), x, y })
  }

  private reset(): void {
    this.clearTimer()
    if (this.state.phase !== 'idle') this.set({ phase: 'idle', fillId: null, overTapId: null, x: 0, y: 0 })
  }

  private clearTimer(): void {
    if (this.timer) clearTimeout(this.timer)
    this.timer = null
  }

  private set(state: DragState): void {
    this.state = state
    this.options.onChange?.({ ...state })
  }
}
