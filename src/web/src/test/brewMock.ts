/* eslint-disable @typescript-eslint/no-explicit-any -- this fake accepts whatever JSON a test sends; the real server validates it */
import { http, HttpResponse } from 'msw'
import type { ApiWarning, Brew, Calendar, Fermenter } from '../features/brews/brewsApi'
import { addWeeks, isoWeekOf, mondayOf, type IsoDate } from '../shared/isoWeek'
import { problem } from './helpers'
import { server } from './setup'

/**
 * A small in-memory BrewTrack for the frontend tests: the calendar, fermenters, brews and undo, speaking the same
 * JSON as the real API. It is deliberately simple (the real rules are tested on the backend) but it keeps versions,
 * computes overlaps and records each command so undo works, so components and stores can be tested end to end.
 */
export interface BrewMock {
  today: IsoDate
  fermenters: Fermenter[]
  brews: Brew[]
  /** Every write, in order, with the body it was sent. */
  calls: { method: string; path: string; body: unknown; commandId: string | null }[]
  /** Makes the next write fail with this problem document. */
  failNext: { status: number; code: string; title: string } | null
  addFermenter(name: string, extra?: Partial<Fermenter>): Fermenter
  addBrew(name: string, slot?: { fermenter: Fermenter; start: IsoDate; weeks: number }, extra?: Partial<Brew>): Brew
}

let counter = 0
const uuid = () => `00000000-0000-4000-8000-${String(++counter).padStart(12, '0')}`

export function mockBrewApi(today: IsoDate = '2026-11-18'): BrewMock {
  const state: BrewMock = {
    today,
    fermenters: [],
    brews: [],
    calls: [],
    failNext: null,
    addFermenter(name, extra = {}) {
      const f: Fermenter = {
        id: uuid(), name, type: 'bucket', capacityL: 25, pressureCapable: false, tempControlled: false,
        sortOrder: state.fermenters.length, notes: null, retiredAt: null, version: '1', ...extra,
      }
      state.fermenters.push(f)
      return f
    },
    addBrew(name, slot, extra = {}) {
      const b = makeBrew(name, slot, extra)
      state.brews.push(b)
      return b
    },
  }

  const history: { id: string; before: unknown; after: unknown; undoOf?: string }[] = []

  function makeBrew(name: string, slot?: { fermenter: Fermenter; start: IsoDate; weeks: number }, extra: Partial<Brew> = {}): Brew {
    return {
      id: uuid(), name, style: null, colour: '#E9A23B', fermenterId: slot?.fermenter.id ?? null,
      startWeek: slot?.start ?? null, durationWeeks: slot?.weeks ?? null,
      endWeek: slot ? addWeeks(slot.start, slot.weeks) : null, volumeL: null, notes: null, source: 'planned',
      bfBatchId: null, bfRecipeId: null, isDone: false, deletedAt: null, version: '1', ...extra,
    }
  }

  const snapshot = () => structuredClone({ fermenters: state.fermenters, brews: state.brews })
  const restore = (s: { fermenters: Fermenter[]; brews: Brew[] }) => {
    state.fermenters = structuredClone(s.fermenters)
    state.brews = structuredClone(s.brews)
  }
  const bump = (row: { version: string }) => {
    row.version = String(Number(row.version) + 1)
  }

  function recompute(brew: Brew) {
    brew.endWeek = brew.startWeek && brew.durationWeeks ? addWeeks(brew.startWeek, brew.durationWeeks) : null
    brew.isDone = brew.endWeek !== null && brew.endWeek <= mondayOf(state.today)
  }

  function overlapsOf(brew: Brew): Brew[] {
    if (!brew.fermenterId || !brew.startWeek) return []
    return state.brews.filter(
      (o) => o.id !== brew.id && !o.deletedAt && o.fermenterId === brew.fermenterId && o.startWeek && o.endWeek &&
        o.startWeek < brew.endWeek! && brew.startWeek! < o.endWeek,
    )
  }

  function warningsFor(brew: Brew): ApiWarning[] {
    const fermenter = state.fermenters.find((f) => f.id === brew.fermenterId)
    return overlapsOf(brew).map((o) => ({
      code: 'BREW_OVERLAP',
      message: `${brew.name} overlaps ${o.name} in ${fermenter?.name ?? 'a fermenter'}.`,
      entityType: 'brew', entityId: brew.id, relatedIds: [o.id],
    }))
  }

  async function write(
    request: Request,
    handler: (body: any, commandId: string) => Response | { data: unknown; warnings?: ApiWarning[] },
    status = 200,
  ): Promise<Response> {
    const text = await request.text()
    const body = text ? JSON.parse(text) : undefined
    const commandId = request.headers.get('x-command-id') ?? uuid()
    state.calls.push({ method: request.method, path: new URL(request.url).pathname, body, commandId: request.headers.get('x-command-id') })
    if (state.failNext) {
      const f = state.failNext
      state.failNext = null
      return problem(f.status, f.code, f.title)
    }
    const before = snapshot()
    const result = handler(body, commandId)
    if (result instanceof Response) return result
    if (!history.some((h) => h.id === commandId)) history.push({ id: commandId, before, after: snapshot() })
    return HttpResponse.json({ commandId, data: result.data, warnings: result.warnings ?? [] }, { status })
  }

  const find = (id: string) => state.brews.find((b) => b.id === id && !b.deletedAt)
  const stale = (row: { version: string }, body: { version?: string }) => body.version !== row.version

  server.use(
    http.get('*/api/calendar', ({ request }) => {
      const url = new URL(request.url)
      const from = url.searchParams.get('from')!
      const to = url.searchParams.get('to')!
      const weeks: Calendar['weeks'] = []
      for (let w = from; w <= to; w = addWeeks(w, 1)) {
        const { year, week } = isoWeekOf(w)
        weeks.push({ weekStart: w, isoYear: year, isoWeek: week, month: w.slice(0, 7), isCurrent: w === mondayOf(state.today) })
      }
      const placed = state.brews.filter((b) => !b.deletedAt && b.fermenterId && b.startWeek! <= to && b.endWeek! > from)
      const inView = new Set(placed.map((b) => b.fermenterId))
      const fermenters = state.fermenters.filter((f) => !f.retiredAt || inView.has(f.id))
      const unscheduled = state.brews.filter((b) => !b.deletedAt && !b.fermenterId)
      const overlaps: Calendar['overlaps'] = []
      for (const b of placed) {
        for (const o of overlapsOf(b)) {
          if (b.id < o.id) {
            overlaps.push({
              fermenterId: b.fermenterId!, brewIds: [b.id, o.id],
              fromWeek: b.startWeek! > o.startWeek! ? b.startWeek! : o.startWeek!,
              toWeek: addWeeks(b.endWeek! < o.endWeek! ? b.endWeek! : o.endWeek!, -1),
            })
          }
        }
      }
      return HttpResponse.json({
        from, to, weeks, fermenters: structuredClone(fermenters), brews: structuredClone(placed), overlaps,
        unscheduled: structuredClone(unscheduled), unscheduledCount: unscheduled.length, layers: { deadlines: [] },
      } satisfies Calendar)
    }),

    http.get('*/api/fermenters', ({ request }) => {
      const includeRetired = new URL(request.url).searchParams.get('includeRetired') === 'true'
      return HttpResponse.json(state.fermenters.filter((f) => includeRetired || !f.retiredAt))
    }),

    http.get('*/api/brews', ({ request }) => {
      const url = new URL(request.url)
      const from = url.searchParams.get('from')
      let rows = state.brews.filter((b) => !b.deletedAt)
      if (url.searchParams.get('unscheduled') === 'true') rows = rows.filter((b) => !b.fermenterId)
      if (from) rows = rows.filter((b) => b.endWeek && b.endWeek > from)
      return HttpResponse.json(rows)
    }),

    http.post('*/api/brews', ({ request }) =>
      write(request, (body) => {
        const slot = body.fermenterId && state.fermenters.find((f) => f.id === body.fermenterId)
        const b = makeBrew(body.name, slot ? { fermenter: slot, start: body.startWeek, weeks: body.durationWeeks } : undefined, {
          style: body.style, volumeL: body.volumeL, notes: body.notes, colour: body.colour ?? '#E9A23B',
        })
        state.brews.push(b)
        return { data: structuredClone(b), warnings: warningsFor(b) }
      }, 201)),

    http.post('*/api/brews/:id/move', ({ request, params }) =>
      write(request, (body) => {
        const b = find(params.id as string)
        if (!b) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(b, body)) return problem(409, 'CONCURRENCY_CONFLICT', 'This brew was changed elsewhere', { current: b })
        const target = state.fermenters.find((f) => f.id === body.fermenterId)
        if (target?.retiredAt) return problem(409, 'FERMENTER_RETIRED', 'Fermenter is retired')
        b.fermenterId = body.fermenterId
        b.startWeek = body.startWeek
        b.durationWeeks = b.durationWeeks ?? 3
        recompute(b)
        bump(b)
        return { data: structuredClone(b), warnings: warningsFor(b) }
      })),

    http.post('*/api/brews/:id/resize', ({ request, params }) =>
      write(request, (body) => {
        const b = find(params.id as string)
        if (!b) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(b, body)) return problem(409, 'CONCURRENCY_CONFLICT', 'This brew was changed elsewhere', { current: b })
        b.startWeek = body.startWeek
        b.durationWeeks = body.durationWeeks
        recompute(b)
        bump(b)
        return { data: structuredClone(b), warnings: warningsFor(b) }
      })),

    http.post('*/api/brews/:id/unschedule', ({ request, params }) =>
      write(request, (body) => {
        const b = find(params.id as string)
        if (!b) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(b, body)) return problem(409, 'CONCURRENCY_CONFLICT', 'This brew was changed elsewhere')
        b.fermenterId = b.startWeek = b.durationWeeks = b.endWeek = null
        bump(b)
        return { data: structuredClone(b) }
      })),

    http.post('*/api/brews/:id/duplicate', ({ request, params }) =>
      write(request, () => {
        const b = find(params.id as string)
        if (!b) return problem(404, 'NOT_FOUND', 'Not found')
        const copy = makeBrew(`${b.name} (copy)`, undefined, { colour: b.colour, style: b.style })
        if (b.fermenterId) {
          copy.fermenterId = b.fermenterId
          copy.durationWeeks = b.durationWeeks
          let start = b.endWeek!
          copy.startWeek = start
          recompute(copy)
          while (overlapsOf(copy).length > 0) {
            start = addWeeks(start, 1)
            copy.startWeek = start
            recompute(copy)
          }
        }
        state.brews.push(copy)
        return { data: structuredClone(copy) }
      }, 201)),

    http.put('*/api/brews/:id', ({ request, params }) =>
      write(request, (body) => {
        const b = find(params.id as string)
        if (!b) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(b, body)) return problem(409, 'CONCURRENCY_CONFLICT', 'This brew was changed elsewhere', { current: b })
        Object.assign(b, {
          name: body.name, style: body.style, colour: body.colour, volumeL: body.volumeL, notes: body.notes,
          fermenterId: body.fermenterId, startWeek: body.startWeek, durationWeeks: body.durationWeeks,
        })
        recompute(b)
        bump(b)
        return { data: structuredClone(b), warnings: warningsFor(b) }
      })),

    http.delete('*/api/brews/:id', ({ request, params }) =>
      write(request, () => {
        const b = find(params.id as string)
        if (!b) return problem(404, 'NOT_FOUND', 'Not found')
        b.deletedAt = '2026-11-18T09:00:00Z'
        bump(b)
        return { data: structuredClone(b) }
      })),

    http.post('*/api/fermenters', ({ request }) =>
      write(request, (body) => {
        if (state.fermenters.some((f) => !f.retiredAt && f.name.toLowerCase() === body.name.toLowerCase()))
          return problem(409, 'FERMENTER_NAME_TAKEN', 'Name already used', { errors: { name: ['Already used by an active fermenter.'] } })
        const f = state.addFermenter(body.name, {
          type: body.type, capacityL: body.capacityL, pressureCapable: body.pressureCapable,
          tempControlled: body.tempControlled, notes: body.notes,
        })
        return { data: structuredClone(f) }
      }, 201)),

    http.put('*/api/fermenters/order', ({ request }) =>
      write(request, (body: { ids: string[] }) => {
        body.ids.forEach((id, index) => {
          const f = state.fermenters.find((x) => x.id === id)!
          f.sortOrder = index
          bump(f)
        })
        state.fermenters.sort((a, b) => a.sortOrder - b.sortOrder)
        return { data: structuredClone(state.fermenters.filter((f) => !f.retiredAt)) }
      })),

    http.put('*/api/fermenters/:id', ({ request, params }) =>
      write(request, (body) => {
        const f = state.fermenters.find((x) => x.id === params.id)
        if (!f) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(f, body)) return problem(409, 'CONCURRENCY_CONFLICT', 'This fermenter was changed elsewhere')
        if (state.fermenters.some((x) => x.id !== f.id && !x.retiredAt && x.name.toLowerCase() === body.name.toLowerCase()))
          return problem(409, 'FERMENTER_NAME_TAKEN', 'Name already used', { errors: { name: ['Already used by an active fermenter.'] } })
        Object.assign(f, {
          name: body.name, type: body.type, capacityL: body.capacityL, pressureCapable: body.pressureCapable,
          tempControlled: body.tempControlled, notes: body.notes,
        })
        bump(f)
        return { data: structuredClone(f) }
      })),

    http.post('*/api/fermenters/:id/retire', ({ request, params }) =>
      write(request, (body) => {
        const f = state.fermenters.find((x) => x.id === params.id)
        if (!f) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(f, body)) return problem(409, 'CONCURRENCY_CONFLICT', 'This fermenter was changed elsewhere')
        f.retiredAt = '2026-11-18T09:00:00Z'
        bump(f)
        const future = state.brews.filter((b) => !b.deletedAt && b.fermenterId === f.id && b.endWeek! > mondayOf(state.today))
        const warnings: ApiWarning[] = future.length
          ? [{ code: 'FERMENTER_HAS_FUTURE_BREWS', message: `${f.name} still has ${future.length} planned brews.`, relatedIds: future.map((b) => b.id) }]
          : []
        return { data: structuredClone(f), warnings }
      })),

    http.post('*/api/fermenters/:id/restore', ({ request, params }) =>
      write(request, (body) => {
        const f = state.fermenters.find((x) => x.id === params.id)
        if (!f) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(f, body)) return problem(409, 'CONCURRENCY_CONFLICT', 'This fermenter was changed elsewhere')
        f.retiredAt = null
        bump(f)
        return { data: structuredClone(f) }
      })),

    http.post('*/api/commands/:id/undo', ({ request, params }) =>
      write(request, (_body, commandId) => {
        const entry = history.find((h) => h.id === params.id)
        if (!entry) return problem(404, 'NOT_FOUND', 'Not found')
        // Stricter than the real server (which checks only the rows involved): refused if anything at all has changed since.
        if (JSON.stringify(entry.after) !== JSON.stringify(snapshot())) return problem(409, 'UNDO_CONFLICT', 'Cannot undo')
        restore(entry.before as { fermenters: Fermenter[]; brews: Brew[] })
        for (const b of state.brews) recompute(b)
        history.push({ id: commandId, before: entry.after, after: snapshot(), undoOf: entry.id })
        const warnings = state.brews.flatMap((b) => (b.deletedAt ? [] : warningsFor(b))).slice(0, 1)
        return { data: { undoneCommandId: entry.id, rowsReverted: 1 }, warnings }
      })),

    http.get('*/api/history', () =>
      HttpResponse.json({
        items: history.map((h, i) => ({
          id: i + 1, at: '2026-11-18T09:00:00Z', commandId: h.id, undoOf: null, command: 'Test', entityType: 'brew',
          entityId: uuid(), action: 'update', summary: `Command ${i + 1}`, undone: false,
        })).reverse(),
        nextBefore: null,
      })),
  )

  return state
}
