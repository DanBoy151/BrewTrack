/* eslint-disable @typescript-eslint/no-explicit-any -- this fake accepts whatever JSON a test sends; the real server validates it */
import { http, HttpResponse } from 'msw'
import type { Override } from '../features/brewfather/brewfatherApi'
import type { IngredientGroup, UsageLine } from '../features/ingredients/ingredientsApi'
import { problem } from './helpers'
import { server } from './setup'

/**
 * A small in-memory BrewTrack for the ingredient screens: batches, their ingredient lines, the groups and names, and the report worked
 * out from them the way the server does it (same normalisation, same grouping), speaking the same JSON. The real rules are tested on
 * the backend, so this keeps just enough to drive the screens, and it records every write.
 */
export interface FakeBatch {
  id: string
  batchNo: number
  name: string
  status: string
  brewDate: string | null
  styleName: string | null
}

export interface FakeLine {
  batchId: string
  category: 'malt' | 'hop' | 'yeast' | 'adjunct'
  name: string
  amount: number
  unit: string
}

export interface IngredientMock {
  batches: FakeBatch[]
  lines: FakeLine[]
  groups: (IngredientGroup & { category: string })[]
  overrides: Override[]
  calls: { method: string; path: string; body: any; query: Record<string, string> }[]
  rederived: number
  addBatch(batch: Partial<FakeBatch> & { id: string }): FakeBatch
  addLine(batchId: string, category: FakeLine['category'], name: string, amount: number, unit?: string): void
  failNext: { status: number; code: string; title: string } | null
}

let counter = 0
const uuid = () => `30000000-0000-4000-8000-${String(++counter).padStart(12, '0')}`

/** The same rule as the server: drop bracketed notes without a number, case-fold, drop punctuation. */
export function normalise(name: string): string {
  const stripped = name.trim().replace(/\s*[([][^\d)\]]*[)\]]/g, ' ')
  const key = stripped.toLowerCase().replace(/['’`]/g, '').replace(/[^\p{L}\p{N}]+/gu, ' ').trim()
  return key || 'unnamed'
}

/** An unassigned row is named after the spelling used most; on a tie the shorter, not all-capitals one wins (as the server does). */
function commonest(raws: string[]): string {
  const counts = new Map<string, number>()
  for (const r of raws) counts.set(r, (counts.get(r) ?? 0) + 1)
  return [...counts].sort(([a, ca], [b, cb]) => cb - ca || Number(a === a.toUpperCase()) - Number(b === b.toUpperCase()) || a.length - b.length || (a < b ? -1 : 1))[0][0]
}

const COUNTED = ['Brewing', 'Fermenting', 'Conditioning', 'Completed', 'Archived']

export function mockIngredientApi(): IngredientMock {
  const state: IngredientMock = {
    batches: [],
    lines: [],
    groups: [],
    overrides: [],
    calls: [],
    rederived: 0,
    failNext: null,
    addBatch(batch) {
      const row: FakeBatch = { batchNo: state.batches.length + 1, name: `Batch ${batch.id}`, status: 'Completed', brewDate: '2026-03-01', styleName: 'Pale Ale', ...batch }
      state.batches.push(row)
      return row
    },
    addLine(batchId, category, name, amount, unit = category === 'malt' ? 'g' : category === 'hop' ? 'g' : category === 'yeast' ? 'pkg' : 'g') {
      state.lines.push({ batchId, category, name, amount, unit })
    },
  }

  const aliases = (): { category: string; key: string; group: IngredientGroup }[] =>
    state.groups.flatMap((g) => g.aliases.map((a: any) => ({ category: g.category, key: a.key, group: g })))
  const groupOf = (category: string, key: string) => aliases().find((a) => a.category === category && a.key === key)?.group ?? null

  function counted(year: number | null): FakeBatch[] {
    return state.batches.filter((b) => COUNTED.includes(b.status) && (year === null || (b.brewDate && Number(b.brewDate.slice(0, 4)) === year)))
  }

  function effective(b: FakeBatch): FakeBatch {
    const date = state.overrides.find((o) => o.entityId === b.id && o.field === 'brewDate')
    const style = state.overrides.find((o) => o.entityId === b.id && o.field === 'styleName')
    return { ...b, brewDate: date ? date.value : b.brewDate, styleName: style ? style.value : b.styleName }
  }

  interface Row { category: string; ref: string; name: string; assigned: boolean; batchId: string; unit: string; amount: number; raw: string; key: string }

  function rowsFor(year: number | null): Row[] {
    const batches = counted(year).map(effective)
    const ids = new Set(batches.map((b) => b.id))
    const rows: Row[] = []
    for (const l of state.lines.filter((x) => ids.has(x.batchId))) {
      const key = normalise(l.name)
      const g = groupOf(l.category, key)
      rows.push({ category: l.category, ref: g ? `g:${g.id}` : `k:${key}`, name: g?.name ?? l.name, assigned: !!g, batchId: l.batchId, unit: l.unit, amount: l.amount, raw: l.name, key })
    }
    for (const b of batches) {
      const style = b.styleName?.trim() || 'No style'
      const key = normalise(style)
      const g = groupOf('style', key)
      rows.push({ category: 'style', ref: g ? `g:${g.id}` : `k:${key}`, name: g?.name ?? style, assigned: !!g, batchId: b.id, unit: 'batch', amount: 1, raw: style, key })
    }
    return rows
  }

  function categories(year: number | null) {
    const rows = rowsFor(year)
    const result: Record<string, any[]> = {}
    for (const category of ['malt', 'hop', 'yeast', 'adjunct', 'style']) {
      const byRef = new Map<string, Row[]>()
      for (const r of rows.filter((x) => x.category === category)) byRef.set(r.ref, [...(byRef.get(r.ref) ?? []), r])
      result[category] = [...byRef.values()]
        .map((group) => {
          const units = new Map<string, number>()
          for (const r of group) units.set(r.unit, (units.get(r.unit) ?? 0) + r.amount)
          return {
            ref: group[0].ref, name: group[0].assigned ? group[0].name : commonest(group.map((r) => r.raw)), assigned: group[0].assigned,
            batches: new Set(group.map((r) => r.batchId)).size,
            totals: [...units].sort(([a], [b]) => a.localeCompare(b)).map(([unit, amount]) => ({ unit, amount })),
            variants: [...new Set(group.map((r) => r.raw))].sort(),
          }
        })
        .sort((a, b) => a.name.localeCompare(b.name))
    }
    return result
  }

  const yearOf = (url: URL) => (url.searchParams.get('year') ? Number(url.searchParams.get('year')) : null)

  function record(request: Request, body: any = null) {
    const url = new URL(request.url)
    state.calls.push({ method: request.method, path: url.pathname, body, query: Object.fromEntries(url.searchParams) })
  }

  async function write(request: Request, handler: (body: any) => any) {
    const body = request.method === 'DELETE' ? null : await request.json().catch(() => null)
    record(request, body)
    if (state.failNext) {
      const f = state.failNext
      state.failNext = null
      return problem(f.status, f.code, f.title)
    }
    const result = handler(body)
    if (result instanceof Response) return result
    return HttpResponse.json({ commandId: request.headers.get('x-command-id') ?? uuid(), data: result, warnings: [] }, { status: request.method === 'POST' ? 201 : 200 })
  }

  const dto = (g: any) => ({ ...g, aliases: g.aliases })
  const find = (id: string) => state.groups.find((g) => g.id === id)

  function newGroup(category: string, name: string): any {
    const g = { id: uuid(), category, name, aliases: [], version: '1' } as any
    state.groups.push(g)
    return g
  }

  server.use(
    http.get('*/api/ingredients/report', ({ request }) => {
      const url = new URL(request.url)
      record(request)
      const year = yearOf(url)
      const years = [...new Set(state.batches.filter((b) => COUNTED.includes(b.status) && b.brewDate).map((b) => Number(effective(b).brewDate!.slice(0, 4))))].sort((a, b) => b - a)
      return HttpResponse.json({ year, years, batches: counted(year).length, categories: categories(year) })
    }),
    http.get('*/api/ingredients/charts', ({ request }) => {
      const url = new URL(request.url)
      record(request)
      const cats = categories(yearOf(url))
      return HttpResponse.json({
        year: yearOf(url),
        styles: cats.style.map((r) => ({ name: r.name, value: r.batches })).sort((a, b) => b.value - a.value),
        hops: cats.hop.map((r) => ({ name: r.name, value: r.totals.find((t: any) => t.unit === 'g')?.amount ?? 0 })).filter((s) => s.value > 0).sort((a, b) => b.value - a.value),
      })
    }),
    http.get('*/api/ingredients/needs-grouping', ({ request }) => {
      record(request)
      const cats = categories(null)
      return HttpResponse.json(
        Object.entries(cats).flatMap(([category, rows]) =>
          rows.filter((r: any) => !r.assigned).map((r: any) => ({ category, key: r.ref.slice(2), name: r.name, batches: r.batches, totals: r.totals, variants: r.variants })),
        ),
      )
    }),
    http.get('*/api/ingredients/lines', ({ request }) => {
      const url = new URL(request.url)
      record(request)
      const category = url.searchParams.get('category')!
      const ref = url.searchParams.get('ref')!
      const year = yearOf(url)
      const batches = new Map(counted(year).map((b) => [b.id, effective(b)]))
      const wanted = rowsFor(year).filter((r) => r.category === category && r.ref === ref)
      return HttpResponse.json(
        wanted.map((r) => {
          const b = batches.get(r.batchId)!
          return { batchId: b.id, batchNo: b.batchNo, batchName: b.name, brewDate: b.brewDate, name: r.raw, amount: r.amount, unit: r.unit, sourceAmount: r.amount, sourceUnit: r.unit, inventoryId: null, local: false }
        }),
      )
    }),
    http.get('*/api/ingredients/groups', ({ request }) => {
      record(request)
      const category = new URL(request.url).searchParams.get('category')
      return HttpResponse.json(state.groups.filter((g) => !category || g.category === category).map(dto))
    }),
    http.get('*/api/overrides', ({ request }) => {
      record(request)
      return HttpResponse.json(state.overrides)
    }),
    http.post('*/api/ingredients/rederive', ({ request }) => {
      record(request)
      state.rederived++
      return HttpResponse.json({ batches: state.batches.length, lines: state.lines.length })
    }),
    http.post('*/api/ingredients/groups', ({ request }) =>
      write(request, (b) => {
        if (state.groups.some((g) => g.category === b.category && normalise(g.name) === normalise(b.name)))
          return problem(409, 'GROUP_EXISTS', 'A group with that name exists')
        return dto(newGroup(b.category, b.name))
      }),
    ),
    http.put('*/api/ingredients/groups/:id', ({ request, params }) =>
      write(request, (b) => {
        const g = find(params.id as string)
        if (!g) return problem(404, 'NOT_FOUND', 'Not found')
        g.name = b.name
        g.version = String(Number(g.version) + 1)
        return dto(g)
      }),
    ),
    http.delete('*/api/ingredients/groups/:id', ({ request, params }) =>
      write(request, () => {
        const g = find(params.id as string)
        if (!g) return problem(404, 'NOT_FOUND', 'Not found')
        if (g.aliases.length) return problem(409, 'GROUP_HAS_NAMES', 'The group still has names')
        state.groups = state.groups.filter((x) => x.id !== g.id)
        return dto(g)
      }),
    ),
    http.post('*/api/ingredients/groups/:id/merge', ({ request, params }) =>
      write(request, (b) => {
        const source = find(params.id as string)
        const target = find(b.targetId)
        if (!source || !target) return problem(404, 'NOT_FOUND', 'Not found')
        target.aliases.push(...source.aliases)
        state.groups = state.groups.filter((x) => x.id !== source.id)
        return dto(target)
      }),
    ),
    http.post('*/api/ingredients/aliases', ({ request }) =>
      write(request, (b) => {
        const key = normalise(b.name)
        for (const g of state.groups) g.aliases = g.aliases.filter((a: any) => !(g.category === b.category && a.key === key))
        const group = b.groupId ? find(b.groupId) : state.groups.find((g) => g.category === b.category && normalise(g.name) === key) ?? newGroup(b.category, b.name.trim())
        if (!group) return problem(404, 'NOT_FOUND', 'Not found')
        group.aliases.push({ id: uuid(), key, version: '1' })
        return dto(group)
      }),
    ),
    http.delete('*/api/ingredients/aliases/:id', ({ request, params }) =>
      write(request, () => {
        const g = state.groups.find((x) => x.aliases.some((a: any) => a.id === params.id))
        if (!g) return problem(404, 'NOT_FOUND', 'Not found')
        g.aliases = g.aliases.filter((a: any) => a.id !== params.id)
        return dto(g)
      }),
    ),
  )
  return state
}

/** An override on a batch, as the API lists it. */
export function batchOverride(batchId: string, field: 'brewDate' | 'styleName', value: string, drift: string | null = null): Override {
  return {
    id: uuid(), entityType: 'bf_batch', entityId: batchId, field, value, upstreamValue: null, driftValue: drift,
    createdAt: '2026-11-01T00:00:00Z', updatedAt: '2026-11-01T00:00:00Z', version: '1',
  } as unknown as Override
}

export type { UsageLine }
