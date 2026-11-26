/* eslint-disable @typescript-eslint/no-explicit-any -- this fake accepts whatever JSON a test sends; the real server validates it */
import { http, HttpResponse } from 'msw'
import type { Brew } from '../features/brews/brewsApi'
import type { AppNotification, Boty, Competition, CompetitionEntry, MedalTally } from '../features/competitions/competitionsApi'
import type { IsoDate } from '../shared/isoWeek'
import { problem } from './helpers'
import { server } from './setup'

/**
 * A small in-memory BrewTrack for the competition tests: competitions with their deadline chain, entries, results, the medal
 * tally, Brewer of the Year and notifications, speaking the same JSON as the real API. The real rules are tested on the
 * backend, so this keeps just enough (the chain, the tally and the points) to drive the screens, and records every write.
 */
export interface CompetitionMock {
  competitions: Competition[]
  entries: CompetitionEntry[]
  notifications: AppNotification[]
  brews: Brew[]
  shown: string[]
  calls: { method: string; path: string; body: any; query: Record<string, string> }[]
  addCompetition(name: string, extra?: Partial<Competition>): Competition
  addBrew(name: string): Brew
  addEntry(competition: Competition, brew: Brew, extra?: Partial<CompetitionEntry>): CompetitionEntry
}

let counter = 0
const uuid = () => `20000000-0000-4000-8000-${String(++counter).padStart(12, '0')}`

function shift(date: string | null, days: number): string | null {
  if (!date) return null
  const d = new Date(`${date}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

export function mockCompetitionApi(): CompetitionMock {
  const state: CompetitionMock = {
    competitions: [],
    entries: [],
    notifications: [],
    brews: [],
    shown: [],
    calls: [],
    addCompetition(name, extra = {}) {
      const shipping = (extra.shippingDeadline as string | undefined) ?? null
      const row = chain({
        id: uuid(), name, location: null, website: null, entryFee: null, feeCurrency: null, maxEntries: null, shippingDetails: null,
        eligibleStyles: null, categories: [], entryDeadline: null, judgingDate: null, shippingDeadline: shipping, conditionBy: null, conditionByIsManual: false,
        proposedConditionBy: null, brewBy: null, brewByIsManual: false, proposedBrewBy: null, countsTowardBoty: true, notes: null,
        seasonYear: 2026, entryCount: 0, retiredAt: null, version: '1', ...extra,
      } as Competition)
      state.competitions.push(row)
      return row
    },
    addBrew(name) {
      const brew = { id: uuid(), name, colour: '#3F6BB5', version: '1' } as unknown as Brew
      state.brews.push(brew)
      return brew
    },
    addEntry(competition, brew, extra = {}) {
      const entry = {
        id: uuid(), competitionId: competition.id, competitionName: competition.name, seasonYear: competition.seasonYear,
        countsTowardBoty: competition.countsTowardBoty, brewId: brew.id, brewName: brew.name, colour: brew.colour, category: null, style: null,
        status: 'planned', medal: null, placing: null, score: null, resultNotes: null, notes: null, points: 0, scoresheets: [],
        retiredAt: null, version: '1', ...extra,
      } as CompetitionEntry
      state.entries.push(entry)
      return entry
    },
  }

  /** The chain the server works out: condition-by is shipping minus 3 weeks, brew-by is condition-by minus 3 weeks. A typed date stays. */
  function chain(c: Competition): Competition {
    const proposedCondition = shift(c.shippingDeadline, -21)
    const condition = c.conditionByIsManual ? (c.conditionBy as string | null) : proposedCondition
    const proposedBrew = shift(condition, -21)
    const brew = c.brewByIsManual ? (c.brewBy as string | null) : proposedBrew
    const year = Number(((c.judgingDate ?? c.shippingDeadline ?? c.entryDeadline ?? '2026') as string).slice(0, 4))
    return {
      ...c, proposedConditionBy: proposedCondition, conditionBy: condition, proposedBrewBy: proposedBrew, brewBy: brew, seasonYear: year,
      entryCount: state.entries.filter((e) => e.competitionId === c.id && !e.retiredAt).length,
    } as Competition
  }

  const points = (medal: string | null) => ({ gold: 3, silver: 2, bronze: 1 })[medal as 'gold'] ?? 0
  const bump = (v: string) => String(Number(v) + 1)

  function refresh(): void {
    state.competitions = state.competitions.map(chain)
    state.entries = state.entries.map((e) => {
      const c = state.competitions.find((x) => x.id === e.competitionId)!
      return { ...e, competitionName: c.name, seasonYear: c.seasonYear, countsTowardBoty: c.countsTowardBoty, points: c.countsTowardBoty ? points(e.medal) : 0 }
    })
  }

  async function write(request: Request, handler: (body: any) => { data: unknown; warnings?: unknown[] } | Response) {
    const url = new URL(request.url)
    const body = request.method === 'DELETE' ? null : await request.json().catch(() => null)
    state.calls.push({ method: request.method, path: url.pathname, body, query: Object.fromEntries(url.searchParams) })
    const result = handler(body)
    if (result instanceof Response) return result
    refresh()
    return HttpResponse.json({ commandId: request.headers.get('x-command-id') ?? uuid(), data: result.data, warnings: result.warnings ?? [] }, { status: request.method === 'POST' ? 201 : 200 })
  }

  const comp = (id: string) => state.competitions.find((c) => c.id === id)
  const entry = (id: string) => state.entries.find((e) => e.id === id)

  server.use(
    http.get('*/api/competitions', ({ request }) => {
      const url = new URL(request.url)
      const includeRetired = url.searchParams.get('includeRetired') === 'true'
      return HttpResponse.json(state.competitions.filter((c) => includeRetired || !c.retiredAt))
    }),
    http.post('*/api/competitions', ({ request }) =>
      write(request, (b) => {
        if (!b.name?.trim()) return problem(400, 'VALIDATION_FAILED', 'Validation failed', { errors: { name: ['Name is required.'] } })
        const row = state.addCompetition(b.name, {
          location: b.location, website: b.website, entryFee: b.entryFee, feeCurrency: b.feeCurrency, maxEntries: b.maxEntries,
          shippingDetails: b.shippingDetails, eligibleStyles: b.eligibleStyles, categories: b.categories ?? [], entryDeadline: b.entryDeadline, judgingDate: b.judgingDate,
          shippingDeadline: b.shippingDeadline, countsTowardBoty: b.countsTowardBoty ?? true, notes: b.notes,
          conditionBy: b.conditionBy, conditionByIsManual: b.conditionBy != null, brewBy: b.brewBy, brewByIsManual: b.brewBy != null,
        })
        return { data: chain(row) }
      }),
    ),
    http.put('*/api/competitions/:id', ({ request, params }) =>
      write(request, (b) => {
        const row = comp(params.id as string)
        if (!row) return problem(404, 'NOT_FOUND', 'Not found')
        Object.assign(row, {
          name: b.name, location: b.location, website: b.website, entryFee: b.entryFee, feeCurrency: b.feeCurrency, maxEntries: b.maxEntries,
          shippingDetails: b.shippingDetails, eligibleStyles: b.eligibleStyles, categories: b.categories ?? [], entryDeadline: b.entryDeadline, judgingDate: b.judgingDate,
          shippingDeadline: b.shippingDeadline, countsTowardBoty: b.countsTowardBoty ?? true, notes: b.notes,
          conditionBy: b.conditionBy, conditionByIsManual: b.conditionBy != null, brewBy: b.brewBy, brewByIsManual: b.brewBy != null,
          version: bump(row.version),
        })
        return { data: chain(row) }
      }),
    ),
    http.post('*/api/competitions/:id/retire', ({ request, params }) =>
      write(request, () => {
        const row = comp(params.id as string)!
        row.retiredAt = '2026-11-18T09:00:00Z'
        row.version = bump(row.version)
        return { data: row }
      }),
    ),
    http.post('*/api/competitions/:id/restore', ({ request, params }) =>
      write(request, () => {
        const row = comp(params.id as string)!
        row.retiredAt = null
        row.version = bump(row.version)
        return { data: row }
      }),
    ),
    http.post('*/api/competitions/:id/reset-deadlines', ({ request, params }) =>
      write(request, (b) => {
        const row = comp(params.id as string)!
        if (b.fields.includes('conditionBy')) row.conditionByIsManual = false
        if (b.fields.includes('brewBy')) row.brewByIsManual = false
        row.version = bump(row.version)
        return { data: chain(row) }
      }),
    ),
    http.get('*/api/competition-entries', () => HttpResponse.json(state.entries)),
    http.post('*/api/competition-entries', ({ request }) =>
      write(request, (b) => {
        const competition = comp(b.competitionId)
        const brew = state.brews.find((x) => x.id === b.brewId)
        if (!competition || !brew) return problem(404, 'NOT_FOUND', 'Not found')
        return { data: state.addEntry(competition, brew, { category: b.category, style: b.style, notes: b.notes }) }
      }),
    ),
    http.put('*/api/competition-entries/:id/result', ({ request, params }) =>
      write(request, (b) => {
        const row = entry(params.id as string)!
        const empty = b.medal == null && b.placing == null && b.score == null && b.resultNotes == null
        Object.assign(row, { medal: b.medal, placing: b.placing, score: b.score, resultNotes: b.resultNotes, status: empty ? 'entered' : 'judged', version: bump(row.version) })
        return { data: row }
      }),
    ),
    http.post('*/api/competition-entries/:id/retire', ({ request, params }) =>
      write(request, () => {
        const row = entry(params.id as string)!
        row.retiredAt = '2026-11-18T09:00:00Z'
        row.version = bump(row.version)
        return { data: row }
      }),
    ),
    http.post('*/api/competition-entries/:id/restore', ({ request, params }) =>
      write(request, () => {
        const row = entry(params.id as string)!
        row.retiredAt = null
        row.version = bump(row.version)
        return { data: row }
      }),
    ),
    http.post('*/api/scoresheet-links', ({ request }) =>
      write(request, (b) => {
        const row = entry(b.entryId)!
        const sheet = { id: uuid(), entryId: row.id, url: b.url, title: b.title }
        row.scoresheets = [...row.scoresheets, sheet]
        return { data: sheet }
      }),
    ),
    http.delete('*/api/scoresheet-links/:id', ({ request, params }) =>
      write(request, () => {
        const row = state.entries.find((e) => e.scoresheets.some((s) => s.id === params.id))!
        const sheet = row.scoresheets.find((s) => s.id === params.id)!
        row.scoresheets = row.scoresheets.filter((s) => s.id !== params.id)
        return { data: sheet }
      }),
    ),
    http.get('*/api/medals', ({ request }) => {
      const url = new URL(request.url)
      const year = url.searchParams.get('year')
      const competitionId = url.searchParams.get('competitionId')
      const rows = state.competitions
        .filter((c) => (!year || c.seasonYear === Number(year)) && (!competitionId || c.id === competitionId))
        .map((c) => {
          const medals = state.entries.filter((e) => e.competitionId === c.id && !e.retiredAt && e.medal).map((e) => e.medal)
          const count = (m: string) => medals.filter((x) => x === m).length
          return { competitionId: c.id, competitionName: c.name, seasonYear: c.seasonYear, countsTowardBoty: c.countsTowardBoty, medals: { gold: count('gold'), silver: count('silver'), bronze: count('bronze'), total: medals.length } }
        })
        .filter((r) => r.medals.total > 0)
      const sum = (k: 'gold' | 'silver' | 'bronze') => rows.reduce((a, r) => a + r.medals[k], 0)
      const totals = { gold: sum('gold'), silver: sum('silver'), bronze: sum('bronze'), total: rows.reduce((a, r) => a + r.medals.total, 0) }
      const years = [...new Set(state.competitions.map((c) => c.seasonYear))].sort((a, b) => b - a)
      return HttpResponse.json({ year: year ? Number(year) : null, competitionId, totals, byCompetition: rows, years } as unknown as MedalTally)
    }),
    http.get('*/api/boty', ({ request }) => {
      const year = Number(new URL(request.url).searchParams.get('year') ?? 2026)
      const counted = state.entries.filter((e) => e.countsTowardBoty && e.seasonYear === year && !e.retiredAt && e.medal)
      const count = (m: string) => counted.filter((e) => e.medal === m).length
      const years = [...new Set([year, ...state.competitions.map((c) => c.seasonYear)])].sort((a, b) => b - a)
      return HttpResponse.json({
        year, pointsPerMedal: { gold: 3, silver: 2, bronze: 1 }, totalPoints: counted.reduce((a, e) => a + points(e.medal), 0),
        medals: { gold: count('gold'), silver: count('silver'), bronze: count('bronze'), total: counted.length }, competitions: 0,
        entries: counted.map((e) => ({ entryId: e.id, competitionId: e.competitionId, competitionName: e.competitionName, brewName: e.brewName, category: e.category, medal: e.medal, points: e.points })),
        years,
      } as unknown as Boty)
    }),
    http.get('*/api/notifications', () => HttpResponse.json(state.notifications)),
    http.post('*/api/notifications/shown', async ({ request }) => {
      const { ids } = (await request.json()) as { ids: string[] }
      state.shown.push(...ids)
      state.notifications = state.notifications.map((n) => (ids.includes(n.id) ? { ...n, shownAt: '2026-11-18T09:00:00Z', popUp: false } : n))
      return HttpResponse.json({ marked: ids.length })
    }),
    http.get('*/api/brews', () => HttpResponse.json(state.brews)),
    http.get('*/api/brewfather/batches', () => HttpResponse.json([])),
  )
  return state
}

export function notification(title: string, dueDate: IsoDate, extra: Partial<AppNotification> = {}): AppNotification {
  return {
    id: uuid(), kind: 'condition_by', sourceType: 'competition', sourceId: uuid(), dueDate, title, detail: null,
    createdAt: '2026-11-18T09:00:00Z', shownAt: null, daysLeft: 5, passed: false, popUp: true, ...extra,
  } as AppNotification
}
