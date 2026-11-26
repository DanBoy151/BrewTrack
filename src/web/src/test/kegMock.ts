/* eslint-disable @typescript-eslint/no-explicit-any -- this fake accepts whatever JSON a test sends; the real server validates it */
import { http, HttpResponse } from 'msw'
import type { ApiWarning, Brew } from '../features/brews/brewsApi'
import type { AssignmentHistory, BoardTap, Lookup, QueueItem, Tap, TapBoard } from '../features/taps/tapsApi'
import type { GridCell, GridRow, Keg, KegFill, KegGrid, KegLoan } from '../features/kegs/kegsApi'
import { addWeeks, isoWeekOf, mondayOf, type IsoDate } from '../shared/isoWeek'
import { problem } from './helpers'
import { server } from './setup'

const DEFAULT_COLOURS = ['#3A86FF', '#FF8C42', '#2BB673', '#B565D9', '#E5484D', '#F2C230', '#14B8A6', '#EC4899']

/**
 * A small in-memory BrewTrack for the keg and tap tests: kegs, fills, loans, taps, queues and undo, speaking the same JSON
 * as the real API. It is deliberately simple (the real rules are tested on the backend): it keeps versions, works out the grid
 * cells and the board, and records every write so tests can check what the screens sent.
 */
interface Assignment {
  id: string
  tapId: string
  kegFillId: string
  fromAt: string
  toAt: string | null
}

export interface KegMock {
  today: IsoDate
  kegs: Keg[]
  fills: KegFill[]
  loans: KegLoan[]
  locations: Lookup[]
  types: Lookup[]
  taps: Tap[]
  assignments: Assignment[]
  queue: (QueueItem & { tapId: string })[]
  brews: Brew[]
  /** Every write, in order, with the body it was sent. */
  calls: { method: string; path: string; body: unknown; query: Record<string, string>; commandId: string | null }[]
  /** Makes the next write fail with this problem document. */
  failNext: { status: number; code: string; title: string; extra?: Record<string, unknown> } | null
  /** Warnings to attach to the next successful write. */
  warnNext: ApiWarning[]
  addKeg(name: string, extra?: Partial<Keg>): Keg
  addFill(keg: Keg, beer: string, week: IsoDate, extra?: Partial<KegFill>): KegFill
  addLoan(keg: Keg, borrower: string, extra?: Partial<KegLoan>): KegLoan
  addLocation(name: string, colour?: string): Lookup
  addType(name: string): Lookup
  addTap(name: string, location: Lookup, type?: Lookup): Tap
  assign(tap: Tap, fill: KegFill): void
  addBrew(name: string, extra?: Partial<Brew>): Brew
  queueBrew(tap: Tap, brew: Brew, extra?: Partial<QueueItem>): QueueItem
}

let counter = 0
const uuid = () => `10000000-0000-4000-8000-${String(++counter).padStart(12, '0')}`

export function mockKegApi(today: IsoDate = '2026-11-18'): KegMock {
  const state: KegMock = {
    today,
    kegs: [],
    fills: [],
    loans: [],
    locations: [],
    types: [],
    taps: [],
    assignments: [],
    queue: [],
    brews: [],
    calls: [],
    failNext: null,
    warnNext: [],
    addKeg(name, extra = {}) {
      const k: Keg = { id: uuid(), name, volumeL: 19, type: 'corny ball-lock', notes: null, sortOrder: state.kegs.length, retiredAt: null, version: '1', ...extra }
      state.kegs.push(k)
      return k
    },
    addFill(keg, beer, week, extra = {}) {
      const f: KegFill = {
        id: uuid(), kegId: keg.id, brewId: null, label: beer, beer, colour: '#5B3A2E', volumeL: 19, filledWeek: week,
        expectedEmptyWeek: null, estimatedEmptyAt: null, emptiedWeek: null, lastWeek: null, status: 'filled', notes: null, version: '1', ...extra,
      }
      state.fills.push(f)
      return f
    },
    addLoan(keg, borrower, extra = {}) {
      const l: KegLoan = {
        id: uuid(), kegId: keg.id, kegName: keg.name, borrower, dateOut: '2026-11-10', expectedReturn: '2026-12-01', returnedOn: null,
        notes: null, overdue: false, daysOverdue: 0, version: '1', ...extra,
      }
      state.loans.push(l)
      return l
    },
    addLocation(name, colour) {
      const l: Lookup = { id: uuid(), name, sortOrder: state.locations.length, retiredAt: null, version: '1', colour: colour ?? DEFAULT_COLOURS[state.locations.length % DEFAULT_COLOURS.length] }
      state.locations.push(l)
      return l
    },
    addType(name) {
      const t: Lookup = { id: uuid(), name, sortOrder: state.types.length, retiredAt: null, version: '1' }
      state.types.push(t)
      return t
    },
    addTap(name, location, type) {
      const t = type ?? state.types[0] ?? state.addType('Normal')
      const tap: Tap = {
        id: uuid(), name, locationId: location.id, locationName: location.name, typeId: t.id, typeName: t.name,
        sortOrder: state.taps.filter((x) => x.locationId === location.id).length, notes: null, retiredAt: null, version: '1',
      }
      state.taps.push(tap)
      return tap
    },
    assign(tap, fill) {
      state.assignments.push({ id: uuid(), tapId: tap.id, kegFillId: fill.id, fromAt: '2026-11-02T12:00:00Z', toAt: null })
    },
    addBrew(name, extra = {}) {
      const b: Brew = {
        id: uuid(), name, style: null, colour: '#E9A23B', fermenterId: null, startWeek: null, durationWeeks: null, endWeek: null,
        volumeL: null, notes: null, source: 'planned', bfBatchId: null, bfRecipeId: null, isDone: false, deletedAt: null, version: '1', ...extra,
      }
      state.brews.push(b)
      return b
    },
    queueBrew(tap, brew, extra = {}) {
      const q = {
        id: uuid(), tapId: tap.id, brewId: brew.id, beerName: brew.name, colour: brew.colour, indicativeDate: null, kegFillId: null,
        sortOrder: state.queue.filter((x) => x.tapId === tap.id).length + 1, brewState: 'unscheduled', notes: null, version: '1', ...extra,
      } as QueueItem & { tapId: string }
      state.queue.push(q)
      return q
    },
  }

  type World = Pick<KegMock, 'kegs' | 'fills' | 'loans' | 'locations' | 'types' | 'taps' | 'assignments' | 'queue'>
  const snapshot = (): World => structuredClone({
    kegs: state.kegs, fills: state.fills, loans: state.loans, locations: state.locations, types: state.types,
    taps: state.taps, assignments: state.assignments, queue: state.queue,
  })
  const restore = (w: World) => Object.assign(state, structuredClone(w))
  const history: { id: string; before: World; after: World; entityType: string }[] = []
  const bump = (row: { version: string }) => {
    row.version = String(Number(row.version) + 1)
  }
  const stale = (row: { version: string }, body: { version?: string }) => body.version !== row.version
  const conflict = (what: string, current: unknown) => problem(409, 'CONCURRENCY_CONFLICT', `This ${what} was changed elsewhere`, { current })

  async function write(
    request: Request,
    handler: (body: any, commandId: string) => Response | { data: unknown; warnings?: ApiWarning[] },
    status = 200,
  ): Promise<Response> {
    const text = await request.text()
    const body = text ? JSON.parse(text) : undefined
    const commandId = request.headers.get('x-command-id') ?? uuid()
    const url = new URL(request.url)
    state.calls.push({
      method: request.method, path: url.pathname, body, query: Object.fromEntries(url.searchParams), commandId: request.headers.get('x-command-id'),
    })
    if (state.failNext) {
      const f = state.failNext
      state.failNext = null
      return problem(f.status, f.code, f.title, f.extra)
    }
    const before = snapshot()
    const result = handler(body, commandId)
    if (result instanceof Response) return result
    const entityType = /\/(taps|tap-)/.test(url.pathname) ? 'tap_assignment' : url.pathname.includes('keg-loans') ? 'keg_loan' : url.pathname.includes('keg-fills') ? 'keg_fill' : 'keg'
    history.push({ id: commandId, before, after: snapshot(), entityType })
    const warnings = [...(result.warnings ?? []), ...state.warnNext]
    state.warnNext = []
    return HttpResponse.json({ commandId, data: result.data, warnings }, { status })
  }

  const clone = <T>(x: T): T => structuredClone(x)
  const weekDates = (from: string, count: number) => Array.from({ length: count }, (_, i) => addWeeks(from, i))

  function cellsFor(keg: Keg, weeks: string[]): GridCell[] {
    const mine = state.fills.filter((f) => f.kegId === keg.id)
    return weeks.map((week) => {
      const covering = mine.filter((f) => f.filledWeek <= week && (!f.lastWeek && !f.emptiedWeek && !f.expectedEmptyWeek ? true : week <= (f.emptiedWeek ?? f.expectedEmptyWeek ?? f.lastWeek ?? week)))
      if (covering.length === 0) return { weekStart: week, state: 'empty', fillId: null, beer: null, colour: null, overlap: false }
      const shown = [...covering].sort((a, b) => b.filledWeek.localeCompare(a.filledWeek))[0]
      return {
        weekStart: week, state: shown.filledWeek === week ? 'newlyFilled' : 'occupied', fillId: shown.id, beer: shown.beer,
        colour: shown.colour ?? null, overlap: covering.length > 1,
      }
    })
  }

  const onTapOf = (kegId: string) => {
    const open = state.assignments.find((a) => !a.toAt && state.fills.find((f) => f.id === a.kegFillId)?.kegId === kegId)
    const tap = open && state.taps.find((t) => t.id === open.tapId)
    return open && tap ? { tapId: tap.id, tapName: tap.name, fillId: open.kegFillId } : null
  }

  /** The live fill covering this week, as the API reports it on a grid row whatever weeks are in view. */
  const currentOf = (kegId: string) => {
    const monday = mondayOf(state.today)
    const [fill] = state.fills
      .filter((f) => f.kegId === kegId && f.status !== 'emptied' && f.filledWeek <= monday && (!f.emptiedWeek && !f.expectedEmptyWeek ? true : monday <= (f.emptiedWeek ?? f.expectedEmptyWeek ?? monday)))
      .sort((a, b) => b.filledWeek.localeCompare(a.filledWeek))
    return fill ? { fillId: fill.id, beer: fill.beer, colour: fill.colour ?? null, filledWeek: fill.filledWeek } : null
  }

  const boardTap = (tap: Tap): BoardTap => {
    const open = state.assignments.find((a) => a.tapId === tap.id && !a.toAt)
    const fill = open && state.fills.find((f) => f.id === open.kegFillId)
    const keg = fill && state.kegs.find((k) => k.id === fill.kegId)
    return {
      tap: { id: tap.id, name: tap.name, typeId: tap.typeId, typeName: tap.typeName, notes: tap.notes, retiredAt: tap.retiredAt, version: tap.version },
      current: open && fill && keg
        ? {
            assignmentId: open.id, since: open.fromAt, kegFill: { id: fill.id, kegId: keg.id, kegName: keg.name, volumeL: fill.volumeL },
            beer: { brewId: fill.brewId, name: fill.beer, style: null, colour: fill.colour ?? null }, volumeRemainingL: null,
          }
        : null,
      queue: clone(state.queue.filter((q) => q.tapId === tap.id).sort((a, b) => a.sortOrder - b.sortOrder)),
    }
  }

  const find = <T extends { id: string }>(rows: T[], id: string) => rows.find((r) => r.id === id)

  server.use(
    // ---- Reads -----------------------------------------------------------------------------------------------
    http.get('*/api/keg-grid', ({ request }) => {
      const url = new URL(request.url)
      const from = url.searchParams.get('from')!
      const count = Number(url.searchParams.get('weeks') ?? 8)
      const includeRetired = url.searchParams.get('includeRetired') === 'true'
      const weekStarts = weekDates(from, count)
      const weeks = weekStarts.map((w) => ({ weekStart: w, isoYear: isoWeekOf(w).year, isoWeek: isoWeekOf(w).week, isCurrent: w === mondayOf(state.today) }))
      const rows: GridRow[] = state.kegs
        .slice()
        .sort((a, b) => a.sortOrder - b.sortOrder)
        .map((keg) => ({ keg, cells: cellsFor(keg, weekStarts) }))
        .filter(({ keg, cells }) => !keg.retiredAt || includeRetired || cells.some((c) => c.state !== 'empty'))
        .map(({ keg, cells }) => {
          const loan = state.loans.find((l) => l.kegId === keg.id && !l.returnedOn)
          return {
            keg: clone(keg),
            loan: loan ? { id: loan.id, borrower: loan.borrower, dateOut: loan.dateOut, expectedReturn: loan.expectedReturn, overdue: loan.overdue } : null,
            onTap: onTapOf(keg.id),
            current: currentOf(keg.id),
            cells,
          } as GridRow
        })
      return HttpResponse.json({ from, weeks, rows } satisfies KegGrid)
    }),

    http.get('*/api/kegs', ({ request }) => {
      const includeRetired = new URL(request.url).searchParams.get('includeRetired') === 'true'
      return HttpResponse.json(state.kegs.filter((k) => includeRetired || !k.retiredAt))
    }),
    http.get('*/api/kegs/:id/fills', ({ params }) =>
      HttpResponse.json(state.fills.filter((f) => f.kegId === params.id).sort((a, b) => b.filledWeek.localeCompare(a.filledWeek)))),
    http.get('*/api/keg-fills/:id', ({ params }) => {
      const f = find(state.fills, params.id as string)
      return f ? HttpResponse.json(f) : problem(404, 'NOT_FOUND', 'Not found')
    }),
    http.get('*/api/keg-fills', ({ request }) => {
      const url = new URL(request.url)
      const status = url.searchParams.get('status')
      const kegId = url.searchParams.get('kegId')
      return HttpResponse.json(state.fills.filter((f) => (!status || f.status === status) && (!kegId || f.kegId === kegId)))
    }),
    http.get('*/api/keg-loans', ({ request }) => {
      const url = new URL(request.url)
      const kegId = url.searchParams.get('kegId')
      const open = url.searchParams.get('open') === 'true'
      return HttpResponse.json(state.loans.filter((l) => (!kegId || l.kegId === kegId) && (!open || !l.returnedOn)))
    }),
    http.get('*/api/brews', () => HttpResponse.json(state.brews.filter((b) => !b.deletedAt))),

    http.get('*/api/tap-board', () => {
      const locations = state.locations
        .slice()
        .sort((a, b) => a.sortOrder - b.sortOrder)
        .map((l) => ({
          id: l.id, name: l.name, colour: l.colour ?? null, retiredAt: l.retiredAt,
          taps: state.taps.filter((t) => t.locationId === l.id && !t.retiredAt).sort((a, b) => a.sortOrder - b.sortOrder).map(boardTap),
        }))
        .filter((l) => !l.retiredAt || l.taps.length > 0)
      return HttpResponse.json({ locations } satisfies TapBoard)
    }),
    http.get('*/api/taps/:id/history', ({ params }) => {
      const rows: AssignmentHistory[] = state.assignments
        .filter((a) => a.tapId === params.id)
        .map((a) => {
          const fill = state.fills.find((f) => f.id === a.kegFillId)!
          const keg = state.kegs.find((k) => k.id === fill.kegId)!
          return { id: a.id, kegFillId: fill.id, kegId: keg.id, kegName: keg.name, beer: fill.beer, colour: fill.colour ?? null, fromAt: a.fromAt, toAt: a.toAt }
        })
        .reverse()
      return HttpResponse.json(rows)
    }),
    http.get('*/api/taps', ({ request }) => {
      const includeRetired = new URL(request.url).searchParams.get('includeRetired') === 'true'
      return HttpResponse.json(state.taps.filter((t) => includeRetired || !t.retiredAt))
    }),
    http.get('*/api/tap-locations', ({ request }) => {
      const includeRetired = new URL(request.url).searchParams.get('includeRetired') === 'true'
      return HttpResponse.json(state.locations.filter((l) => includeRetired || !l.retiredAt))
    }),
    http.get('*/api/tap-types', ({ request }) => {
      const includeRetired = new URL(request.url).searchParams.get('includeRetired') === 'true'
      return HttpResponse.json(state.types.filter((l) => includeRetired || !l.retiredAt))
    }),
    http.get('*/api/history', () => {
      const items = history.slice().reverse().map((h, i) => ({
        id: i + 1, at: '2026-11-18T09:00:00Z', commandId: h.id, undoOf: null, command: 'Test', entityType: h.entityType, entityId: h.id,
        action: 'update', summary: `Change ${history.length - i}`, undone: false,
      }))
      return HttpResponse.json({ items, nextBefore: null })
    }),

    // ---- Kegs ------------------------------------------------------------------------------------------------
    http.post('*/api/kegs', ({ request }) =>
      write(request, (body) => {
        if (state.kegs.some((k) => !k.retiredAt && k.name.toLowerCase() === body.name.toLowerCase()))
          return problem(409, 'KEG_NAME_TAKEN', 'Name already used', { detail: `There is already an active keg called ${body.name}.` })
        const k = state.addKeg(body.name, { volumeL: body.volumeL, type: body.type, notes: body.notes })
        return { data: clone(k) }
      }, 201)),
    http.put('*/api/kegs/order', ({ request }) =>
      write(request, (body) => {
        body.ids.forEach((id: string, i: number) => {
          const k = find(state.kegs, id)
          if (k) k.sortOrder = i
        })
        return { data: clone(state.kegs) }
      })),
    http.put('*/api/kegs/:id', ({ request, params }) =>
      write(request, (body) => {
        const k = find(state.kegs, params.id as string)
        if (!k) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(k, body)) return conflict('keg', k)
        Object.assign(k, { name: body.name, volumeL: body.volumeL, type: body.type, notes: body.notes })
        bump(k)
        return { data: clone(k) }
      })),
    http.post('*/api/kegs/:id/retire', ({ request, params }) =>
      write(request, (body) => {
        const k = find(state.kegs, params.id as string)
        if (!k) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(k, body)) return conflict('keg', k)
        k.retiredAt = '2026-11-18T09:00:00Z'
        bump(k)
        return { data: clone(k) }
      })),
    http.post('*/api/kegs/:id/restore', ({ request, params }) =>
      write(request, (body) => {
        const k = find(state.kegs, params.id as string)
        if (!k) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(k, body)) return conflict('keg', k)
        k.retiredAt = null
        bump(k)
        return { data: clone(k) }
      })),

    // ---- Fills -----------------------------------------------------------------------------------------------
    http.post('*/api/keg-fills', ({ request }) =>
      write(request, (body) => {
        const keg = find(state.kegs, body.kegId)
        if (!keg) return problem(404, 'NOT_FOUND', 'Not found')
        const brew = body.brewId ? find(state.brews, body.brewId) : undefined
        const fill = state.addFill(keg, brew?.name ?? body.label, body.filledWeek, {
          brewId: body.brewId, label: body.label, volumeL: body.volumeL, expectedEmptyWeek: body.expectedEmptyWeek,
          status: body.status ?? 'planned', notes: body.notes, colour: brew?.colour ?? null,
        })
        return { data: clone(fill) }
      }, 201)),
    http.put('*/api/keg-fills/:id', ({ request, params }) =>
      write(request, (body) => {
        const f = find(state.fills, params.id as string)
        if (!f) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(f, body)) return conflict('fill', f)
        const brew = body.brewId ? find(state.brews, body.brewId) : undefined
        Object.assign(f, {
          kegId: body.kegId, brewId: body.brewId, label: body.label, volumeL: body.volumeL, filledWeek: body.filledWeek,
          expectedEmptyWeek: body.expectedEmptyWeek, status: body.status, emptiedWeek: body.status === 'emptied' ? (body.emptiedWeek ?? mondayOf(state.today)) : null,
          notes: body.notes, beer: brew?.name ?? body.label ?? f.beer,
        })
        bump(f)
        return { data: clone(f) }
      })),
    http.post('*/api/keg-fills/:id/empty', ({ request, params }) =>
      write(request, (body) => {
        const f = find(state.fills, params.id as string)
        if (!f) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(f, body)) return conflict('fill', f)
        f.status = 'emptied'
        f.emptiedWeek = body.emptiedWeek ?? mondayOf(state.today)
        bump(f)
        return { data: clone(f) }
      })),
    http.delete('*/api/keg-fills/:id', ({ request, params }) =>
      write(request, () => {
        const f = find(state.fills, params.id as string)
        if (!f) return problem(404, 'NOT_FOUND', 'Not found')
        if (state.assignments.some((a) => a.kegFillId === f.id))
          return problem(409, 'FILL_HAS_TAP_HISTORY', 'This fill has been on a tap')
        state.fills = state.fills.filter((x) => x.id !== f.id)
        return { data: clone(f) }
      })),

    // ---- Loans -----------------------------------------------------------------------------------------------
    http.post('*/api/kegs/:id/loans', ({ request, params }) =>
      write(request, (body) => {
        const keg = find(state.kegs, params.id as string)
        if (!keg) return problem(404, 'NOT_FOUND', 'Not found')
        if (state.loans.some((l) => l.kegId === keg.id && !l.returnedOn)) return problem(409, 'KEG_ALREADY_LOANED', 'Keg is already out')
        const loan = state.addLoan(keg, body.borrower, { dateOut: body.dateOut, expectedReturn: body.expectedReturn, notes: body.notes })
        return { data: clone(loan) }
      }, 201)),
    http.put('*/api/keg-loans/:id', ({ request, params }) =>
      write(request, (body) => {
        const l = find(state.loans, params.id as string)
        if (!l) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(l, body)) return conflict('loan', l)
        Object.assign(l, { borrower: body.borrower, dateOut: body.dateOut, expectedReturn: body.expectedReturn, notes: body.notes })
        bump(l)
        return { data: clone(l) }
      })),
    http.post('*/api/keg-loans/:id/return', ({ request, params }) =>
      write(request, (body) => {
        const l = find(state.loans, params.id as string)
        if (!l) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(l, body)) return conflict('loan', l)
        l.returnedOn = body.returnedOn ?? state.today
        l.overdue = false
        bump(l)
        return { data: clone(l) }
      })),

    // ---- Locations and types ---------------------------------------------------------------------------------
    ...(['tap-locations', 'tap-types'] as const).flatMap((path) => {
      const rows = () => (path === 'tap-locations' ? state.locations : state.types)
      const label = path === 'tap-locations' ? 'location' : 'type'
      return [
        http.post(`*/api/${path}`, ({ request }) =>
          write(request, (body) => {
            if (rows().some((r) => !r.retiredAt && r.name.toLowerCase() === body.name.toLowerCase()))
              return problem(409, `${label.toUpperCase()}_NAME_TAKEN`, 'Name already used', { detail: `There is already an active tap ${label} called ${body.name}.` })
            return { data: clone(path === 'tap-locations' ? state.addLocation(body.name, body.colour ?? undefined) : state.addType(body.name)) }
          }, 201)),
        http.put(`*/api/${path}/order`, ({ request }) =>
          write(request, (body) => {
            body.ids.forEach((id: string, i: number) => {
              const r = find(rows(), id)
              if (r) r.sortOrder = i
            })
            return { data: clone(rows()) }
          })),
        http.put(`*/api/${path}/:id`, ({ request, params }) =>
          write(request, (body) => {
            const r = find(rows(), params.id as string)
            if (!r) return problem(404, 'NOT_FOUND', 'Not found')
            if (stale(r, body)) return conflict(label, r)
            r.name = body.name
            if (path === 'tap-locations' && body.colour) r.colour = body.colour
            bump(r)
            return { data: clone(r) }
          })),
        http.post(`*/api/${path}/:id/retire`, ({ request, params }) =>
          write(request, (body) => {
            const r = find(rows(), params.id as string)
            if (!r) return problem(404, 'NOT_FOUND', 'Not found')
            if (stale(r, body)) return conflict(label, r)
            r.retiredAt = '2026-11-18T09:00:00Z'
            bump(r)
            return { data: clone(r) }
          })),
        http.post(`*/api/${path}/:id/restore`, ({ request, params }) =>
          write(request, (body) => {
            const r = find(rows(), params.id as string)
            if (!r) return problem(404, 'NOT_FOUND', 'Not found')
            if (stale(r, body)) return conflict(label, r)
            r.retiredAt = null
            bump(r)
            return { data: clone(r) }
          })),
      ]
    }),

    // ---- Taps ------------------------------------------------------------------------------------------------
    http.post('*/api/taps', ({ request }) =>
      write(request, (body) => {
        if (state.taps.some((t) => !t.retiredAt && t.name.toLowerCase() === body.name.toLowerCase()))
          return problem(409, 'TAP_NAME_TAKEN', 'Name already used', { detail: `There is already an active tap called ${body.name} in that location.` })
        const location = find(state.locations, body.locationId)
        const type = find(state.types, body.typeId)
        if (!location || !type) return problem(404, 'NOT_FOUND', 'Not found')
        const tap = state.addTap(body.name, location, type)
        tap.notes = body.notes
        return { data: clone(tap) }
      }, 201)),
    http.put('*/api/taps/order', ({ request }) =>
      write(request, (body) => {
        const counters = new Map<string, number>()
        for (const item of body.items) {
          const t = find(state.taps, item.id)
          const location = find(state.locations, item.locationId)
          if (!t || !location) continue
          const n = counters.get(item.locationId) ?? 0
          counters.set(item.locationId, n + 1)
          Object.assign(t, { sortOrder: n, locationId: location.id, locationName: location.name })
        }
        return { data: clone(state.taps) }
      })),
    http.put('*/api/taps/:id', ({ request, params }) =>
      write(request, (body) => {
        const t = find(state.taps, params.id as string)
        if (!t) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(t, body)) return conflict('tap', t)
        const location = find(state.locations, body.locationId)!
        const type = find(state.types, body.typeId)!
        Object.assign(t, { name: body.name, notes: body.notes, locationId: location.id, locationName: location.name, typeId: type.id, typeName: type.name })
        bump(t)
        return { data: clone(t) }
      })),
    http.post('*/api/taps/:id/retire', ({ request, params }) =>
      write(request, (body) => {
        const t = find(state.taps, params.id as string)
        if (!t) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(t, body)) return conflict('tap', t)
        for (const a of state.assignments.filter((x) => x.tapId === t.id && !x.toAt)) a.toAt = '2026-11-18T09:00:00Z'
        state.queue = state.queue.filter((q) => q.tapId !== t.id)
        t.retiredAt = '2026-11-18T09:00:00Z'
        bump(t)
        return { data: clone(t) }
      })),
    http.post('*/api/taps/:id/restore', ({ request, params }) =>
      write(request, (body) => {
        const t = find(state.taps, params.id as string)
        if (!t) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(t, body)) return conflict('tap', t)
        t.retiredAt = null
        bump(t)
        return { data: clone(t) }
      })),

    // ---- What is on a tap ------------------------------------------------------------------------------------
    http.post('*/api/taps/:id/assign', ({ request, params }) =>
      write(request, (body) => {
        const tap = find(state.taps, params.id as string)
        const fill = find(state.fills, body.kegFillId)
        if (!tap || !fill) return problem(404, 'NOT_FOUND', 'Not found')
        const elsewhere = state.assignments.find((a) => a.kegFillId === fill.id && !a.toAt && a.tapId !== tap.id)
        if (elsewhere && !body.moveFromTap) {
          const other = find(state.taps, elsewhere.tapId)!
          return problem(409, 'FILL_ALREADY_ON_TAP', 'That keg is on another tap', { detail: `It is on ${other.name}.`, current: { tapId: other.id, tapName: other.name, fillId: fill.id } })
        }
        const here = state.assignments.find((a) => a.tapId === tap.id && !a.toAt)
        if (here && body.replace === false) return problem(409, 'TAP_ALREADY_HAS_KEG', 'The tap already has a keg')
        const at = '2026-11-18T09:00:00Z'
        if (here) here.toAt = at
        if (elsewhere) elsewhere.toAt = at
        const created: Assignment = { id: uuid(), tapId: tap.id, kegFillId: fill.id, fromAt: at, toAt: null }
        state.assignments.push(created)
        const first = state.queue.filter((q) => q.tapId === tap.id).sort((a, b) => a.sortOrder - b.sortOrder)[0]
        const consumed = first && fill.brewId && first.brewId === fill.brewId ? first.id : null
        if (consumed) state.queue = state.queue.filter((q) => q.id !== consumed)
        return { data: { endedAssignment: here ? clone(here) : null, newAssignment: clone(created), endedOnOtherTap: elsewhere ? clone(elsewhere) : null, consumedQueueItemId: consumed } }
      })),
    http.post('*/api/taps/:id/clear', ({ request, params }) =>
      write(request, () => {
        const open = state.assignments.find((a) => a.tapId === params.id && !a.toAt)
        if (open) open.toAt = '2026-11-18T09:00:00Z'
        return { data: { endedAssignment: open ? clone(open) : null } }
      })),

    // ---- Queue -----------------------------------------------------------------------------------------------
    http.post('*/api/taps/:id/queue', ({ request, params }) =>
      write(request, (body) => {
        const tap = find(state.taps, params.id as string)
        const brew = find(state.brews, body.brewId)
        if (!tap || !brew) return problem(404, 'NOT_FOUND', 'Not found')
        return { data: clone(state.queueBrew(tap, brew, { indicativeDate: body.indicativeDate, kegFillId: body.kegFillId })) }
      }, 201)),
    http.put('*/api/taps/:id/queue/order', ({ request, params }) =>
      write(request, (body) => {
        body.itemIds.forEach((id: string, i: number) => {
          const q = find(state.queue, id)
          if (q) q.sortOrder = i + 1
        })
        return { data: clone(state.queue.filter((q) => q.tapId === params.id).sort((a, b) => a.sortOrder - b.sortOrder)) }
      })),
    http.put('*/api/tap-queue-items/:id', ({ request, params }) =>
      write(request, (body) => {
        const q = find(state.queue, params.id as string)
        if (!q) return problem(404, 'NOT_FOUND', 'Not found')
        if (stale(q, body)) return conflict('queue item', q)
        Object.assign(q, { kegFillId: body.kegFillId, indicativeDate: body.indicativeDate, notes: body.notes })
        bump(q)
        return { data: clone(q) }
      })),
    http.delete('*/api/tap-queue-items/:id', ({ request, params }) =>
      write(request, () => {
        const q = find(state.queue, params.id as string)
        if (!q) return problem(404, 'NOT_FOUND', 'Not found')
        state.queue = state.queue.filter((x) => x.id !== q.id)
        return { data: clone(q) }
      })),

    // ---- Undo ------------------------------------------------------------------------------------------------
    http.post('*/api/commands/:id/undo', ({ request, params }) =>
      write(request, (_body, commandId) => {
        const entry = history.find((h) => h.id === params.id)
        if (!entry) return problem(404, 'NOT_FOUND', 'Not found')
        // Refused when the world has moved on since the command, like the real thing.
        if (JSON.stringify(snapshot()) !== JSON.stringify(entry.after)) return problem(409, 'UNDO_CONFLICT', 'Cannot undo')
        restore(entry.before)
        return { data: { undoneCommandId: params.id, rowsReverted: 1, commandId } }
      })),
  )

  return state
}
