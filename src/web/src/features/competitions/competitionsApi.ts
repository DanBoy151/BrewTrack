import { commandHeader as header, withNulls } from '../../shared/api/commands'
import { call, client } from '../../shared/api/client'
import type { components } from '../../shared/api/schema'
import type { IsoDate } from '../../shared/isoWeek'
import type { Envelope } from '../brews/brewsApi'

export type Competition = components['schemas']['CompetitionDto']
export type CompetitionEntry = components['schemas']['EntryDto']
export type Scoresheet = components['schemas']['ScoresheetDto']
export type AppNotification = components['schemas']['NotificationDto']
export type MedalTally = components['schemas']['MedalTallyDto']
export type Boty = components['schemas']['BotyDto']

export type Medal = 'gold' | 'silver' | 'bronze'
export type EntryStatus = 'planned' | 'entered' | 'judged'
export type DeadlineKind = 'brew_by' | 'condition_by' | 'shipping_deadline' | 'entry_deadline'

/** A deadline flag in the calendar's `layers.deadlines` list. The generated type leaves the list untyped. */
export interface DeadlineMarker {
  kind: DeadlineKind
  date: IsoDate
  weekStart: IsoDate
  competitionId: string
  competitionName: string
  label: string
  isManual: boolean
}

/**
 * What the form sends. `conditionBy` and `brewBy` are only the dates the user typed: null means "use the proposed date",
 * so a form sends null for a date it did not touch and the date back for one that is already manual.
 */
export interface CompetitionFields {
  name: string
  location?: string | null
  website?: string | null
  entryFee?: number | null
  feeCurrency?: string | null
  maxEntries?: number | null
  shippingDetails?: string | null
  eligibleStyles?: string | null
  categories?: { name: string; styles: string[] }[] | null
  entryDeadline?: IsoDate | null
  judgingDate?: IsoDate | null
  shippingDeadline?: IsoDate | null
  conditionBy?: IsoDate | null
  brewBy?: IsoDate | null
  countsTowardBoty?: boolean
  notes?: string | null
}

export interface EntryFields {
  competitionId: string
  brewId?: string | null
  bfBatchId?: string | null
  category?: string | null
  style?: string | null
  status?: 'planned' | 'entered' | null
  notes?: string | null
}

export interface ResultFields {
  medal: Medal | null
  placing?: number | null
  score?: number | null
  resultNotes?: string | null
}

const COMPETITION_KEYS = [
  'location', 'website', 'entryFee', 'feeCurrency', 'maxEntries', 'shippingDetails', 'eligibleStyles', 'categories', 'entryDeadline', 'judgingDate',
  'shippingDeadline', 'conditionBy', 'brewBy', 'countsTowardBoty', 'notes',
] as const
const ENTRY_KEYS = ['brewId', 'bfBatchId', 'category', 'style', 'status', 'notes'] as const
const RESULT_KEYS = ['medal', 'placing', 'score', 'resultNotes'] as const

/** Narrows the calendar's untyped deadline list. */
export function deadlinesOf(list: unknown[] | undefined): DeadlineMarker[] {
  return (list ?? []).filter((m): m is DeadlineMarker => !!m && typeof m === 'object' && 'weekStart' in m && 'kind' in m)
}

/** The calls the competition screens make. Every write carries an `X-Command-Id`, so a retry after a dropped connection is refused instead of applied twice. */
export const competitionsApi = {
  list: (query: { includeRetired?: boolean; year?: number } = {}): Promise<Competition[]> =>
    call(() => client().GET('/api/competitions', { params: { query } })),

  entries: (query: { competitionId?: string; brewId?: string; includeRetired?: boolean } = {}): Promise<CompetitionEntry[]> =>
    call(() => client().GET('/api/competition-entries', { params: { query } })),

  medals: (query: { year?: number; competitionId?: string } = {}): Promise<MedalTally> =>
    call(() => client().GET('/api/medals', { params: { query } })),

  boty: (year?: number): Promise<Boty> => call(() => client().GET('/api/boty', { params: { query: { year } } })),

  create: (body: CompetitionFields, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/competitions', { body: withNulls(body, COMPETITION_KEYS) as never, params: { header: header(commandId) } }),
    ) as Promise<Envelope<Competition>>,

  update: (id: string, body: CompetitionFields & { version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/competitions/{id}', {
        params: { path: { id }, header: header(commandId) },
        body: withNulls(body, COMPETITION_KEYS) as never,
      }),
    ) as Promise<Envelope<Competition>>,

  retire: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/competitions/{id}/retire', { params: { path: { id }, header: header(commandId) }, body: { version } }),
    ) as Promise<Envelope<Competition>>,

  restore: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/competitions/{id}/restore', { params: { path: { id }, header: header(commandId) }, body: { version } }),
    ) as Promise<Envelope<Competition>>,

  resetDeadlines: (id: string, fields: ('conditionBy' | 'brewBy')[], version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/competitions/{id}/reset-deadlines', {
        params: { path: { id }, header: header(commandId) },
        body: { fields, version },
      }),
    ) as Promise<Envelope<Competition>>,

  createEntry: (body: EntryFields, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/competition-entries', { body: withNulls(body, ENTRY_KEYS) as never, params: { header: header(commandId) } }),
    ) as Promise<Envelope<CompetitionEntry>>,

  updateEntry: (
    id: string,
    body: { competitionId: string; category?: string | null; status: EntryStatus; notes?: string | null; version: string },
    commandId = crypto.randomUUID(),
  ) =>
    call(() =>
      client().PUT('/api/competition-entries/{id}', {
        params: { path: { id }, header: header(commandId) },
        body: withNulls(body, ['category', 'notes'] as const) as never,
      }),
    ) as Promise<Envelope<CompetitionEntry>>,

  recordResult: (id: string, body: ResultFields & { version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/competition-entries/{id}/result', {
        params: { path: { id }, header: header(commandId) },
        body: withNulls(body, RESULT_KEYS) as never,
      }),
    ) as Promise<Envelope<CompetitionEntry>>,

  retireEntry: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/competition-entries/{id}/retire', { params: { path: { id }, header: header(commandId) }, body: { version } }),
    ) as Promise<Envelope<CompetitionEntry>>,

  restoreEntry: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/competition-entries/{id}/restore', { params: { path: { id }, header: header(commandId) }, body: { version } }),
    ) as Promise<Envelope<CompetitionEntry>>,

  addScoresheet: (entryId: string, url: string, title: string | null = null, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/scoresheet-links', { params: { header: header(commandId) }, body: { entryId, url, title } }),
    ) as Promise<Envelope<Scoresheet>>,

  removeScoresheet: (id: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().DELETE('/api/scoresheet-links/{id}', { params: { path: { id }, header: header(commandId) } }),
    ) as Promise<Envelope<Scoresheet>>,

  notifications: (popups = false): Promise<AppNotification[]> =>
    call(() => client().GET('/api/notifications', { params: { query: { popups } } })),

  markShown: (ids: string[]): Promise<{ marked: number }> =>
    call(() => client().POST('/api/notifications/shown', { body: { ids } })) as Promise<{ marked: number }>,
}
