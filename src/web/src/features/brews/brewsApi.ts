import { call, client } from '../../shared/api/client'
import type { components } from '../../shared/api/schema'
import type { IsoDate } from '../../shared/isoWeek'

export type Brew = components['schemas']['BrewDto']
export type Fermenter = components['schemas']['FermenterDto']
export type Calendar = components['schemas']['CalendarResponse']
export type CalendarWeek = components['schemas']['CalendarWeek']
export type CalendarOverlap = components['schemas']['CalendarOverlap']
export type HistoryEntry = components['schemas']['HistoryEntry']

export interface ApiWarning {
  code: string
  message: string
  entityType?: string | null
  entityId?: string | null
  relatedIds?: string[] | null
}

/** What every write returns (API Outline, section 2.2). */
export interface Envelope<T> {
  commandId: string
  data: T
  warnings: ApiWarning[]
}

export interface BrewFields {
  name: string
  style?: string | null
  colour?: string | null
  volumeL?: number | null
  notes?: string | null
  fermenterId?: string | null
  startWeek?: IsoDate | null
  durationWeeks?: number | null
  /** The Brewfather batch and recipe this brew is linked to. Blank means no link. */
  bfBatchId?: string | null
  bfRecipeId?: string | null
}

export interface FermenterFields {
  name: string
  type: string
  capacityL: number
  pressureCapable: boolean
  tempControlled: boolean
  notes?: string | null
}

const header = (commandId: string) => ({ 'X-Command-Id': commandId })

/**
 * The generated request types list every nullable field as required, because the server's records have no optional
 * members. This fills the ones a caller left out with null so callers can leave them out.
 */
function withNulls<T extends object, K extends string>(body: T, keys: readonly K[]): T & Record<K, unknown> {
  const filled = { ...body } as Record<string, unknown>
  for (const key of keys) filled[key] ??= null
  return filled as T & Record<K, unknown>
}

const BREW_KEYS = ['style', 'colour', 'volumeL', 'notes', 'fermenterId', 'startWeek', 'durationWeeks', 'bfBatchId', 'bfRecipeId'] as const
const FERMENTER_KEYS = ['notes'] as const

/**
 * The calls the brew calendar makes. Every write carries an `X-Command-Id`, so a retry after a dropped connection
 * is refused by the server instead of applying twice (API Outline, section 2.4).
 */
export const brewsApi = {
  calendar: (from: IsoDate, to: IsoDate, includeRetired = false): Promise<Calendar> =>
    call(() => client().GET('/api/calendar', { params: { query: { from, to, includeRetired } } })),

  fermenters: (includeRetired = false): Promise<Fermenter[]> =>
    call(() => client().GET('/api/fermenters', { params: { query: { includeRetired } } })),

  brews: (query: { from?: IsoDate; unscheduled?: boolean; q?: string } = {}): Promise<Brew[]> =>
    call(() => client().GET('/api/brews', { params: { query } })),

  createBrew: (body: BrewFields, commandId = crypto.randomUUID()): Promise<Envelope<Brew>> =>
    call(() => client().POST('/api/brews', { body: withNulls(body, BREW_KEYS) as never, params: { header: header(commandId) } })) as Promise<Envelope<Brew>>,

  updateBrew: (id: string, body: BrewFields & { colour: string; version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/brews/{id}', { params: { path: { id }, header: header(commandId) }, body: withNulls(body, BREW_KEYS) as never }),
    ) as Promise<Envelope<Brew>>,

  moveBrew: (id: string, body: { fermenterId: string; startWeek: IsoDate; version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/brews/{id}/move', { params: { path: { id }, header: header(commandId) }, body }),
    ) as Promise<Envelope<Brew>>,

  resizeBrew: (id: string, body: { startWeek: IsoDate; durationWeeks: number; version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/brews/{id}/resize', { params: { path: { id }, header: header(commandId) }, body }),
    ) as Promise<Envelope<Brew>>,

  unscheduleBrew: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/brews/{id}/unschedule', { params: { path: { id }, header: header(commandId) }, body: { version } }),
    ) as Promise<Envelope<Brew>>,

  duplicateBrew: (id: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/brews/{id}/duplicate', { params: { path: { id }, header: header(commandId) } }),
    ) as Promise<Envelope<Brew>>,

  deleteBrew: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().DELETE('/api/brews/{id}', { params: { path: { id }, query: { version }, header: header(commandId) } }),
    ) as Promise<Envelope<Brew>>,

  createFermenter: (body: FermenterFields, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/fermenters', { body: withNulls(body, FERMENTER_KEYS) as never, params: { header: header(commandId) } })) as Promise<Envelope<Fermenter>>,

  updateFermenter: (id: string, body: FermenterFields & { version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/fermenters/{id}', { params: { path: { id }, header: header(commandId) }, body: withNulls(body, FERMENTER_KEYS) as never }),
    ) as Promise<Envelope<Fermenter>>,

  retireFermenter: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/fermenters/{id}/retire', { params: { path: { id }, header: header(commandId) }, body: { version } }),
    ) as Promise<Envelope<Fermenter>>,

  restoreFermenter: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/fermenters/{id}/restore', { params: { path: { id }, header: header(commandId) }, body: { version } }),
    ) as Promise<Envelope<Fermenter>>,

  reorderFermenters: (ids: string[], commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/fermenters/order', { params: { header: header(commandId) }, body: { ids } }),
    ) as Promise<Envelope<Fermenter[]>>,

  /** Undo, or redo (an undo of the undo). The returned command id is what redo needs. */
  undo: (commandId: string, newCommandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/commands/{commandId}/undo', { params: { path: { commandId }, header: header(newCommandId) } }),
    ) as Promise<Envelope<{ undoneCommandId: string; rowsReverted: number }>>,

  history: (limit = 50): Promise<{ items: HistoryEntry[]; nextBefore: number | string | null }> =>
    call(() => client().GET('/api/history', { params: { query: { limit } } })) as never,
}
