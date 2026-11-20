/* eslint-disable @typescript-eslint/no-explicit-any -- this fake accepts whatever JSON a test sends; the real server validates it */
import { http, HttpResponse } from 'msw'
import type { Batch, BatchDetail, IngredientLine, Override, Recipe } from '../features/brewfather/brewfatherApi'
import type { Brew } from '../features/brews/brewsApi'
import { problem, type MockApi } from './helpers'
import { server } from './setup'

/**
 * A small in-memory Brewfather side of BrewTrack for the frontend tests: the cached batches and recipes, overrides with drift,
 * brew linking and the refresh. It works out the effective values the way the server does (override first, then upstream).
 * The real rules are tested on the backend. A refresh marks the provider as syncing until the test finishes it.
 */
export interface BfMock {
  batches: Batch[]
  details: Record<string, { ingredients: IngredientLine[]; readings: BatchDetail['readings'] }>
  recipes: Recipe[]
  overrides: Override[]
  brews: Brew[]
  /** Every write and refresh, in order. */
  calls: { method: string; path: string; body: unknown; query: Record<string, string> }[]
  failNext: { status: number; code: string; title: string; extra?: Record<string, unknown> } | null
  /** How many times the status was read while a sync was running, so a test can finish it after a few. */
  syncReads: number
  addBatch(name: string, extra?: Partial<Batch>): Batch
  addRecipe(name: string, extra?: Partial<Recipe>): Recipe
  /** Makes the sync that a refresh started finish (successfully by default). */
  finishSync(ok?: boolean): void
  /** The user has overridden a field of a batch. */
  override(batchId: string, field: string, value: string): Override
  /** Brewfather changes an overridden field: the override gets a drift value. */
  drift(batchId: string, field: string, value: string): Override
}

let counter = 0
const uuid = () => `20000000-0000-4000-8000-${String(++counter).padStart(12, '0')}`

export function mockBrewfatherApi(statusApi: MockApi, now = '2026-11-18T09:00:00Z'): BfMock {
  const state: BfMock = {
    batches: [],
    details: {},
    recipes: [],
    overrides: [],
    brews: [],
    calls: [],
    failNext: null,
    syncReads: 0,
    addBatch(name, extra = {}) {
      const n = state.batches.length + 1
      const b: Batch = {
        id: `bf-${n}`, batchNo: 180 + n, name, status: 'Fermenting', hidden: false, archived: false, brewDate: '2026-11-02', styleName: 'American Pale Ale',
        styleCategory: 'Pale American Ale', styleCategoryNumber: '18', styleLetter: 'B', styleGuide: 'BJCP 2021', recipeId: null, batchSizeL: 20,
        estimatedOg: 1.052, estimatedFg: 1.011, estimatedIbu: 40, estimatedColour: 6.5, measuredOg: 1.054, measuredAbv: 5.4, brewId: null, brewName: null,
        upstream: { name, brewDate: '2026-11-02', styleName: 'American Pale Ale' }, overrides: [], hasDrift: false, syncedAt: now, ...extra,
      }
      state.batches.push(b)
      state.details[b.id] = { ingredients: [], readings: null }
      return b
    },
    addRecipe(name, extra = {}) {
      const r: Recipe = {
        id: `rc-${state.recipes.length + 1}`, name, styleName: 'American IPA', styleCategory: null, styleCategoryNumber: null, styleLetter: null,
        styleGuide: null, batchSizeL: 20, og: 1.06, fg: 1.012, abv: 6.2, ibu: 55, colour: 7, upstream: { name, styleName: 'American IPA' },
        overrides: [], hasDrift: false, syncedAt: now, ...extra,
      }
      state.recipes.push(r)
      return r
    },
    finishSync(ok = true) {
      const p = statusApi.providers.find((x) => x.id === 'brewfather')
      if (!p) return
      p.syncing = false
      p.lastAttemptAt = now
      if (ok) Object.assign(p, { state: 'healthy', lastSuccessAt: now, lastError: null })
      else Object.assign(p, { state: p.lastSuccessAt ? 'degraded' : 'down', lastError: 'Brewfather answered 503.' })
    },
    override(batchId, field, value) {
      const b = batch(batchId)!
      const upstream = (b.upstream as Record<string, string | null | undefined>)[field] ?? ''
      const o: Override = { id: uuid(), entityType: 'bf_batch', entityId: batchId, field, value, upstreamValue: String(upstream), driftValue: null, version: '1' }
      state.overrides.push(o)
      refresh(batchId)
      return o
    },
    drift(batchId, field, value) {
      const o = state.overrides.find((x) => x.entityId === batchId && x.field === field)!
      o.driftValue = value
      refresh(batchId)
      return o
    },
  }

  const clone = <T>(x: T): T => structuredClone(x)
  const batch = (id: string) => state.batches.find((b) => b.id === id)

  /** Recomputes the effective values and the override list of a batch, as the server does when it reads. */
  function refresh(batchId: string) {
    const b = batch(batchId)
    if (b) {
      const mine = state.overrides.filter((o) => o.entityId === batchId)
      const value = (field: string, upstream: string | null) => mine.find((o) => o.field === field)?.value ?? upstream
      b.name = value('name', b.upstream.name) ?? b.upstream.name
      b.brewDate = (value('brewDate', b.upstream.brewDate ?? null) as string | null) ?? null
      b.styleName = value('styleName', b.upstream.styleName ?? null) ?? null
      b.overrides = clone(mine)
      b.hasDrift = mine.some((o) => o.driftValue != null)
    }
    const r = state.recipes.find((x) => x.id === batchId)
    if (r) {
      const mine = state.overrides.filter((o) => o.entityId === batchId)
      r.name = mine.find((o) => o.field === 'name')?.value ?? r.upstream.name
      r.overrides = clone(mine)
      r.hasDrift = mine.some((o) => o.driftValue != null)
    }
  }

  async function write(request: Request, handler: (body: any) => Response | { data: unknown; warnings?: any[] }, status = 200) {
    const text = await request.text()
    const body = text ? JSON.parse(text) : undefined
    const url = new URL(request.url)
    state.calls.push({ method: request.method, path: url.pathname, body, query: Object.fromEntries(url.searchParams) })
    if (state.failNext) {
      const f = state.failNext
      state.failNext = null
      return problem(f.status, f.code, f.title, f.extra)
    }
    const result = handler(body)
    if (result instanceof Response) return result
    return HttpResponse.json({ commandId: request.headers.get('x-command-id') ?? uuid(), data: result.data, warnings: result.warnings ?? [] }, { status })
  }

  server.use(
    // Reading the status while a sync runs counts as a look, so a test can let it finish after some.
    http.get('*/api/status', () => {
      if (statusApi.providers.some((p) => p.syncing)) state.syncReads++
      return HttpResponse.json({ appVersion: '0.1.0', serverTime: now, providers: statusApi.providers.map((p) => ({ syncing: false, lastAttemptAt: null, ...p })) })
    }),

    http.post('*/api/integrations/:provider/refresh', ({ request, params }) => {
      const url = new URL(request.url)
      state.calls.push({ method: 'POST', path: url.pathname, body: undefined, query: Object.fromEntries(url.searchParams) })
      const p = statusApi.providers.find((x) => x.id === params.provider)
      if (!p) return problem(404, 'NOT_FOUND', 'Not found')
      if (p.state === 'unconfigured') return HttpResponse.json({ started: false, alreadyRunning: false, provider: p })
      if (p.syncing) return HttpResponse.json({ started: false, alreadyRunning: true, provider: p })
      p.syncing = true
      return HttpResponse.json({ started: true, alreadyRunning: false, provider: p })
    }),

    http.get('*/api/brewfather/batches', ({ request }) => {
      const url = new URL(request.url)
      const status = url.searchParams.get('status')
      const q = url.searchParams.get('q')?.toLowerCase()
      const linked = url.searchParams.get('linked')
      const hidden = url.searchParams.get('includeHidden') === 'true'
      let rows = state.batches.filter((b) => hidden || (!b.hidden && !b.archived))
      if (status) rows = rows.filter((b) => b.status === status)
      if (q) rows = rows.filter((b) => b.name.toLowerCase().includes(q) || (b.styleName ?? '').toLowerCase().includes(q) || String(b.batchNo) === q.replace('#', ''))
      if (linked) rows = rows.filter((b) => (b.brewId != null) === (linked === 'true'))
      rows = rows.sort((a, b) => (b.batchNo ?? 0) - (a.batchNo ?? 0))
      const offset = Number(url.searchParams.get('offset') ?? 0)
      const limit = url.searchParams.get('limit')
      rows = rows.slice(offset, limit === null ? undefined : offset + Number(limit))
      return HttpResponse.json(clone(rows))
    }),
    http.get('*/api/brewfather/batches/:id', ({ params }) => {
      const b = batch(params.id as string)
      return b ? HttpResponse.json({ batch: clone(b), ...clone(state.details[b.id]) }) : problem(404, 'NOT_FOUND', 'Not found')
    }),
    http.get('*/api/brewfather/recipes', ({ request }) => {
      const q = new URL(request.url).searchParams.get('q')?.toLowerCase()
      return HttpResponse.json(clone(state.recipes.filter((r) => !q || r.name.toLowerCase().includes(q) || (r.styleName ?? '').toLowerCase().includes(q))))
    }),
    http.get('*/api/brewfather/recipes/:id', ({ params }) => {
      const r = state.recipes.find((x) => x.id === params.id)
      return r ? HttpResponse.json({ recipe: clone(r), ingredients: [] }) : problem(404, 'NOT_FOUND', 'Not found')
    }),
    http.get('*/api/overrides', ({ request }) => {
      const drifted = new URL(request.url).searchParams.get('drifted') === 'true'
      return HttpResponse.json(clone(state.overrides.filter((o) => !drifted || o.driftValue != null)))
    }),

    http.put('*/api/overrides', ({ request }) =>
      write(request, (body) => {
        const target = body.entityType === 'bf_batch' ? batch(body.entityId) : state.recipes.find((r) => r.id === body.entityId)
        if (!target) return problem(404, 'NOT_FOUND', 'Not found')
        let o = state.overrides.find((x) => x.entityId === body.entityId && x.field === body.field)
        if (o) {
          o.value = body.value
          o.version = String(Number(o.version) + 1)
        } else {
          const upstream = body.entityType === 'bf_batch' ? (target as Batch).upstream[body.field as 'name'] : (target as Recipe).upstream[body.field as 'name']
          o = { id: uuid(), entityType: body.entityType, entityId: body.entityId, field: body.field, value: body.value, upstreamValue: String(upstream ?? ''), driftValue: null, version: '1' }
          state.overrides.push(o)
        }
        refresh(body.entityId)
        return { data: clone(o) }
      })),
    http.post('*/api/overrides/:id/keep', ({ request, params }) =>
      write(request, () => {
        const o = state.overrides.find((x) => x.id === params.id)
        if (!o) return problem(404, 'NOT_FOUND', 'Not found')
        if (o.driftValue == null) return problem(409, 'NO_DRIFT', 'Nothing to resolve')
        o.upstreamValue = o.driftValue
        o.driftValue = null
        o.version = String(Number(o.version) + 1)
        refresh(o.entityId)
        return { data: clone(o) }
      })),
    http.delete('*/api/overrides/:id', ({ request, params }) =>
      write(request, () => {
        const o = state.overrides.find((x) => x.id === params.id)
        if (!o) return problem(404, 'NOT_FOUND', 'Not found')
        const target = batch(o.entityId)
        if (target && o.driftValue != null) {
          // Accepting Brewfather's new value: upstream is now what drifted.
          (target.upstream as any)[o.field] = o.driftValue
        }
        state.overrides = state.overrides.filter((x) => x.id !== o.id)
        refresh(o.entityId)
        return { data: clone(o) }
      })),
    http.post('*/api/brewfather/batches/:id/brew', ({ request, params }) =>
      write(request, () => {
        const b = batch(params.id as string)
        if (!b) return problem(404, 'NOT_FOUND', 'Not found')
        let brew = state.brews.find((x) => x.bfBatchId === b.id)
        if (!brew) {
          brew = {
            id: uuid(), name: b.name, style: b.styleName ?? null, colour: '#E9A23B', fermenterId: null, startWeek: null, durationWeeks: null,
            endWeek: null, volumeL: b.batchSizeL ?? null, notes: null, source: 'from_batch', bfBatchId: b.id, bfRecipeId: b.recipeId ?? null,
            isDone: false, deletedAt: null, version: '1',
          }
          state.brews.push(brew)
          b.brewId = brew.id
          b.brewName = brew.name
        }
        return { data: clone(brew) }
      })),
  )

  return state
}
