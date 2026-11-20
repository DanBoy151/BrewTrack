import { commandHeader as header, withNulls } from '../../shared/api/commands'
import { call, client } from '../../shared/api/client'
import type { components } from '../../shared/api/schema'
import type { IsoDate } from '../../shared/isoWeek'
import type { Envelope } from '../brews/brewsApi'

export type Lookup = components['schemas']['LookupDto']
export type Tap = components['schemas']['TapDto']
export type TapBoard = components['schemas']['TapBoardResponse']
export type BoardLocation = components['schemas']['BoardLocation']
export type BoardTap = components['schemas']['BoardTap']
export type QueueItem = components['schemas']['QueueItemDto']
export type AssignResult = components['schemas']['AssignResult']
export type AssignmentHistory = components['schemas']['AssignmentHistoryDto']

export type LookupKind = 'location' | 'type'

export interface TapFields {
  name: string
  locationId: string
  typeId: string
  notes?: string | null
}

/** The calls the tap screens make. Locations and types have the same shape, so one set of calls serves both. */
export const tapsApi = {
  board: (includeRetired = false): Promise<TapBoard> =>
    call(() => client().GET('/api/tap-board', { params: { query: { includeRetired } } })),

  taps: (includeRetired = false): Promise<Tap[]> =>
    call(() => client().GET('/api/taps', { params: { query: { includeRetired } } })),

  history: (tapId: string): Promise<AssignmentHistory[]> =>
    call(() => client().GET('/api/taps/{id}/history', { params: { path: { id: tapId } } })),

  lookups: (kind: LookupKind, includeRetired = false): Promise<Lookup[]> =>
    kind === 'location'
      ? call(() => client().GET('/api/tap-locations', { params: { query: { includeRetired } } }))
      : call(() => client().GET('/api/tap-types', { params: { query: { includeRetired } } })),

  /** A location may also be given a card colour; left out, the server picks the next default one. A type has no colour. */
  createLookup: (kind: LookupKind, name: string, colour?: string | null, commandId = crypto.randomUUID()) =>
    (kind === 'location'
      ? call(() => client().POST('/api/tap-locations', { body: { name, colour: colour ?? null }, params: { header: header(commandId) } }))
      : call(() => client().POST('/api/tap-types', { body: { name }, params: { header: header(commandId) } }))) as Promise<Envelope<Lookup>>,

  renameLookup: (kind: LookupKind, id: string, name: string, version: string, colour?: string | null, commandId = crypto.randomUUID()) =>
    (kind === 'location'
      ? call(() => client().PUT('/api/tap-locations/{id}', { params: { path: { id }, header: header(commandId) }, body: { name, version, colour: colour ?? null } }))
      : call(() => client().PUT('/api/tap-types/{id}', { params: { path: { id }, header: header(commandId) }, body: { name, version } }))) as Promise<Envelope<Lookup>>,

  retireLookup: (kind: LookupKind, id: string, version: string, commandId = crypto.randomUUID()) =>
    (kind === 'location'
      ? call(() => client().POST('/api/tap-locations/{id}/retire', { params: { path: { id }, header: header(commandId) }, body: { version } }))
      : call(() => client().POST('/api/tap-types/{id}/retire', { params: { path: { id }, header: header(commandId) }, body: { version } }))) as Promise<Envelope<Lookup>>,

  restoreLookup: (kind: LookupKind, id: string, version: string, commandId = crypto.randomUUID()) =>
    (kind === 'location'
      ? call(() => client().POST('/api/tap-locations/{id}/restore', { params: { path: { id }, header: header(commandId) }, body: { version } }))
      : call(() => client().POST('/api/tap-types/{id}/restore', { params: { path: { id }, header: header(commandId) }, body: { version } }))) as Promise<Envelope<Lookup>>,

  reorderLookups: (kind: LookupKind, ids: string[], commandId = crypto.randomUUID()) =>
    (kind === 'location'
      ? call(() => client().PUT('/api/tap-locations/order', { params: { header: header(commandId) }, body: { ids } }))
      : call(() => client().PUT('/api/tap-types/order', { params: { header: header(commandId) }, body: { ids } }))) as Promise<Envelope<Lookup[]>>,

  createTap: (body: TapFields, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/taps', { body: withNulls(body, ['notes'] as const) as never, params: { header: header(commandId) } })) as Promise<Envelope<Tap>>,

  updateTap: (id: string, body: TapFields & { version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/taps/{id}', { params: { path: { id }, header: header(commandId) }, body: withNulls(body, ['notes'] as const) as never }),
    ) as Promise<Envelope<Tap>>,

  retireTap: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/taps/{id}/retire', { params: { path: { id }, header: header(commandId) }, body: { version } })) as Promise<Envelope<Tap>>,

  restoreTap: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/taps/{id}/restore', { params: { path: { id }, header: header(commandId) }, body: { version } })) as Promise<Envelope<Tap>>,

  reorderTaps: (items: { id: string; locationId: string }[], commandId = crypto.randomUUID()) =>
    call(() => client().PUT('/api/taps/order', { params: { header: header(commandId) }, body: { items } })) as Promise<Envelope<Tap[]>>,

  assign: (tapId: string, kegFillId: string, options: { moveFromTap?: boolean; replace?: boolean } = {}, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/taps/{id}/assign', {
        params: { path: { id: tapId }, header: header(commandId) },
        body: { kegFillId, at: null, moveFromTap: options.moveFromTap ?? null, replace: options.replace ?? null },
      }),
    ) as Promise<Envelope<AssignResult>>,

  clear: (tapId: string, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/taps/{id}/clear', { params: { path: { id: tapId }, header: header(commandId) }, body: { at: null } })) as Promise<
      Envelope<{ endedAssignment: unknown }>
    >,

  addToQueue: (
    tapId: string,
    body: { brewId: string; kegFillId?: string | null; indicativeDate?: IsoDate | null; notes?: string | null; position?: number | null },
    commandId = crypto.randomUUID(),
  ) =>
    call(() =>
      client().POST('/api/taps/{id}/queue', {
        params: { path: { id: tapId }, header: header(commandId) },
        body: withNulls(body, ['kegFillId', 'indicativeDate', 'notes', 'position'] as const) as never,
      }),
    ) as Promise<Envelope<QueueItem>>,

  updateQueueItem: (
    id: string,
    body: { kegFillId?: string | null; indicativeDate?: IsoDate | null; notes?: string | null; tapId?: string | null; version: string },
    commandId = crypto.randomUUID(),
  ) =>
    call(() =>
      client().PUT('/api/tap-queue-items/{id}', {
        params: { path: { id }, header: header(commandId) },
        body: withNulls(body, ['kegFillId', 'indicativeDate', 'notes', 'tapId'] as const) as never,
      }),
    ) as Promise<Envelope<QueueItem>>,

  reorderQueue: (tapId: string, itemIds: string[], commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/taps/{id}/queue/order', { params: { path: { id: tapId }, header: header(commandId) }, body: { itemIds } }),
    ) as Promise<Envelope<QueueItem[]>>,

  removeQueueItem: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().DELETE('/api/tap-queue-items/{id}', { params: { path: { id }, query: { version }, header: header(commandId) } }),
    ) as Promise<Envelope<QueueItem>>,
}
