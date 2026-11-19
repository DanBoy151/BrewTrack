import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { HOLD_MS, KegDragController, MOUSE_THRESHOLD_PX, SCROLL_SLOP_PX, type DragState } from './kegDrag'

/** The taps sit side by side: tap-1 for x 0 to 99, tap-2 for x 100 to 199, nothing beyond. */
const hitTest = (x: number) => (x < 0 || x >= 200 ? null : x < 100 ? 'tap-1' : 'tap-2')

let drops: [string, string][]
let states: DragState[]
let controller: KegDragController

beforeEach(() => {
  vi.useFakeTimers()
  drops = []
  states = []
  controller = new KegDragController({
    hitTest,
    onDrop: (fillId, tapId) => drops.push([fillId, tapId]),
    onChange: (s) => states.push(s),
  })
})

afterEach(() => vi.useRealTimers())

describe('a mouse drag', () => {
  it('waits for a few pixels of movement, so a click is never a drag', () => {
    controller.pointerDown('fill-1', 10, 10, 'mouse')
    controller.pointerMove(10 + MOUSE_THRESHOLD_PX - 1, 10)

    expect(controller.current.phase).toBe('pending')
    expect(controller.pointerUp(10, 10)).toBe(false)
    expect(drops).toEqual([])
    expect(controller.current.phase).toBe('idle')
  })

  it('lifts once the pointer has moved far enough and tracks the tap underneath', () => {
    controller.pointerDown('fill-1', 10, 10, 'mouse')
    controller.pointerMove(30, 10)

    expect(controller.dragging).toBe(true)
    expect(controller.current).toMatchObject({ phase: 'dragging', fillId: 'fill-1', overTapId: 'tap-1', x: 30, y: 10 })

    controller.pointerMove(150, 10)
    expect(controller.current.overTapId).toBe('tap-2')
    controller.pointerMove(300, 10)
    expect(controller.current.overTapId).toBeNull()
  })

  it('drops on the tap under the pointer when it is released', () => {
    controller.pointerDown('fill-1', 10, 10, 'mouse')
    controller.pointerMove(50, 10)
    controller.pointerMove(150, 10)

    expect(controller.pointerUp(150, 10)).toBe(true)

    expect(drops).toEqual([['fill-1', 'tap-2']])
    expect(controller.current.phase).toBe('idle')
  })

  it('cancels when released outside every tap', () => {
    controller.pointerDown('fill-1', 10, 10, 'mouse')
    controller.pointerMove(50, 10)

    expect(controller.pointerUp(500, 10)).toBe(false)

    expect(drops).toEqual([])
    expect(controller.current.phase).toBe('idle')
  })

  it('cancels with Escape and ignores what comes after', () => {
    controller.pointerDown('fill-1', 10, 10, 'mouse')
    controller.pointerMove(50, 10)
    controller.cancel()
    controller.pointerMove(150, 10)

    expect(controller.pointerUp(150, 10)).toBe(false)
    expect(drops).toEqual([])
  })

  it('reports each change so the page can draw the ghost and the highlight', () => {
    controller.pointerDown('fill-1', 10, 10, 'mouse')
    controller.pointerMove(30, 10)
    controller.pointerMove(150, 10)
    controller.pointerUp(150, 10)

    expect(states.map((s) => s.phase)).toEqual(['pending', 'dragging', 'dragging', 'idle'])
    expect(states.map((s) => s.overTapId)).toEqual([null, 'tap-1', 'tap-2', null])
  })

  it('ignores movement when nothing is pressed', () => {
    controller.pointerMove(50, 10)

    expect(states).toEqual([])
    expect(controller.pointerUp(50, 10)).toBe(false)
  })

  it('starts afresh when a new press comes in the middle of another', () => {
    controller.pointerDown('fill-1', 10, 10, 'mouse')
    controller.pointerMove(50, 10)
    controller.pointerDown('fill-2', 120, 10, 'mouse')
    controller.pointerMove(140, 10)
    controller.pointerUp(140, 10)

    expect(drops).toEqual([['fill-2', 'tap-2']])
  })
})

describe('a touch or pen drag', () => {
  it.each(['touch', 'pen'] as const)('lifts only after holding for %s', (kind) => {
    controller.pointerDown('fill-1', 10, 10, kind)

    vi.advanceTimersByTime(HOLD_MS - 1)
    expect(controller.dragging).toBe(false)
    vi.advanceTimersByTime(1)
    expect(controller.dragging).toBe(true)
    expect(controller.current.overTapId).toBe('tap-1')
  })

  it('drops where it was released after the hold', () => {
    controller.pointerDown('fill-1', 10, 10, 'touch')
    vi.advanceTimersByTime(HOLD_MS)
    controller.pointerMove(150, 12)

    expect(controller.pointerUp(150, 12)).toBe(true)
    expect(drops).toEqual([['fill-1', 'tap-2']])
  })

  it('treats movement during the hold as a scroll and never lifts', () => {
    controller.pointerDown('fill-1', 10, 10, 'touch')
    controller.pointerMove(10, 10 + SCROLL_SLOP_PX + 1)
    vi.advanceTimersByTime(HOLD_MS * 2)

    expect(controller.dragging).toBe(false)
    expect(controller.current.phase).toBe('idle')
    expect(controller.pointerUp(10, 30)).toBe(false)
    expect(drops).toEqual([])
  })

  it('forgives a little finger wobble during the hold', () => {
    controller.pointerDown('fill-1', 10, 10, 'touch')
    controller.pointerMove(10 + SCROLL_SLOP_PX - 1, 10)
    vi.advanceTimersByTime(HOLD_MS)

    expect(controller.dragging).toBe(true)
  })

  it('a tap that ends before the hold is over is not a drag', () => {
    controller.pointerDown('fill-1', 10, 10, 'touch')
    vi.advanceTimersByTime(100)

    expect(controller.pointerUp(10, 10)).toBe(false)
    vi.advanceTimersByTime(HOLD_MS)
    expect(controller.dragging).toBe(false)
    expect(drops).toEqual([])
  })
})
