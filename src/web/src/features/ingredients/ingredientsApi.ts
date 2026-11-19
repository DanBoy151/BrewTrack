import { commandHeader as header } from '../../shared/api/commands'
import { call, client } from '../../shared/api/client'
import type { components } from '../../shared/api/schema'
import type { Envelope } from '../brews/brewsApi'

export type IngredientReport = components['schemas']['ReportDto']
export type ReportRow = components['schemas']['ReportRowDto']
export type NeedsGrouping = components['schemas']['NeedsGroupingDto']
export type UsageLine = components['schemas']['UsageLineDto']
export type IngredientGroup = components['schemas']['GroupDto']
export type Charts = components['schemas']['ChartsDto']
export type Total = components['schemas']['Total']
export type ChartSlice = components['schemas']['ChartSlice']

export type Category = 'malt' | 'hop' | 'yeast' | 'adjunct' | 'style'

/** The categories in the order the screen shows them, with the words it uses (D5: adjuncts and salts are included). */
export const CATEGORIES: { value: Category; label: string; noun: string }[] = [
  { value: 'malt', label: 'Malts', noun: 'malt' },
  { value: 'hop', label: 'Hops', noun: 'hop' },
  { value: 'yeast', label: 'Yeast', noun: 'yeast' },
  { value: 'adjunct', label: 'Adjuncts & salts', noun: 'adjunct' },
  { value: 'style', label: 'Styles', noun: 'style' },
]

/** The calls the ingredient screens make. The report reads what the last sync left, so it works while Brewfather is down. */
export const ingredientsApi = {
  report: (year?: number | null): Promise<IngredientReport> =>
    call(() => client().GET('/api/ingredients/report', { params: { query: { year: year ?? undefined } } })),

  charts: (year?: number | null): Promise<Charts> =>
    call(() => client().GET('/api/ingredients/charts', { params: { query: { year: year ?? undefined } } })),

  needsGrouping: (): Promise<NeedsGrouping[]> => call(() => client().GET('/api/ingredients/needs-grouping')),

  lines: (category: Category, ref: string, year?: number | null): Promise<UsageLine[]> =>
    call(() => client().GET('/api/ingredients/lines', { params: { query: { category, ref, year: year ?? undefined } } })),

  groups: (category?: Category): Promise<IngredientGroup[]> =>
    call(() => client().GET('/api/ingredients/groups', { params: { query: { category } } })),

  rederive: (): Promise<{ batches: number; lines: number }> => call(() => client().POST('/api/ingredients/rederive')) as never,

  createGroup: (category: Category, name: string, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/ingredients/groups', { body: { category, name }, params: { header: header(commandId) } })) as Promise<Envelope<IngredientGroup>>,

  renameGroup: (id: string, name: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/ingredients/groups/{id}', { params: { path: { id }, header: header(commandId) }, body: { name, version } }),
    ) as Promise<Envelope<IngredientGroup>>,

  deleteGroup: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().DELETE('/api/ingredients/groups/{id}', { params: { path: { id }, query: { version }, header: header(commandId) } }),
    ) as Promise<Envelope<IngredientGroup>>,

  mergeGroups: (sourceId: string, targetId: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/ingredients/groups/{id}/merge', { params: { path: { id: sourceId }, header: header(commandId) }, body: { targetId } }),
    ) as Promise<Envelope<IngredientGroup>>,

  /** With no group the name gets a group of its own. */
  assign: (category: Category, name: string, groupId: string | null, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/ingredients/aliases', { body: { category, name, groupId }, params: { header: header(commandId) } })) as Promise<
      Envelope<IngredientGroup>
    >,

  unassign: (id: string, commandId = crypto.randomUUID()) =>
    call(() => client().DELETE('/api/ingredients/aliases/{id}', { params: { path: { id }, header: header(commandId) } })) as Promise<
      Envelope<IngredientGroup>
    >,
}
