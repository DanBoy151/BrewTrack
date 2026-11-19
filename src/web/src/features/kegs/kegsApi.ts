import { commandHeader as header, withNulls } from '../../shared/api/commands'
import { call, client } from '../../shared/api/client'
import type { components } from '../../shared/api/schema'
import type { IsoDate } from '../../shared/isoWeek'
import type { Envelope } from '../brews/brewsApi'

export type Keg = components['schemas']['KegDto']
export type KegFill = components['schemas']['KegFillDto']
export type KegLoan = components['schemas']['KegLoanDto']
export type KegDetail = components['schemas']['KegDetailDto']
export type KegGrid = components['schemas']['KegGridResponse']
export type GridRow = components['schemas']['GridRowDto']
export type GridCell = components['schemas']['GridCellDto']
export type GridWeek = components['schemas']['GridWeek']

export type FillStatus = 'planned' | 'filled' | 'emptied'

export interface KegFields {
  name: string
  volumeL: number
  type: string
  notes?: string | null
}

export interface FillFields {
  kegId: string
  brewId?: string | null
  label?: string | null
  volumeL: number
  filledWeek: IsoDate
  expectedEmptyWeek?: IsoDate | null
  notes?: string | null
}

export interface LoanFields {
  borrower: string
  dateOut: IsoDate
  expectedReturn: IsoDate
  notes?: string | null
}

const FILL_KEYS = ['brewId', 'label', 'expectedEmptyWeek', 'status', 'notes'] as const
const FILL_UPDATE_KEYS = ['brewId', 'label', 'expectedEmptyWeek', 'emptiedWeek', 'notes'] as const

/** The calls the keg screens make. Every write carries an `X-Command-Id`, so a retry after a dropped connection is refused instead of applied twice. */
export const kegsApi = {
  grid: (from: IsoDate, weeks = 8, includeRetired = false): Promise<KegGrid> =>
    call(() => client().GET('/api/keg-grid', { params: { query: { from, weeks, includeRetired } } })),

  kegs: (includeRetired = false): Promise<Keg[]> =>
    call(() => client().GET('/api/kegs', { params: { query: { includeRetired } } })),

  keg: (id: string): Promise<KegDetail> => call(() => client().GET('/api/kegs/{id}', { params: { path: { id } } })),

  fillsOf: (kegId: string): Promise<KegFill[]> =>
    call(() => client().GET('/api/kegs/{id}/fills', { params: { path: { id: kegId } } })),

  fill: (id: string): Promise<KegFill> => call(() => client().GET('/api/keg-fills/{id}', { params: { path: { id } } })),

  fills: (query: { status?: FillStatus; kegId?: string } = {}): Promise<KegFill[]> =>
    call(() => client().GET('/api/keg-fills', { params: { query } })),

  loans: (query: { open?: boolean; kegId?: string } = {}): Promise<KegLoan[]> =>
    call(() => client().GET('/api/keg-loans', { params: { query } })),

  createKeg: (body: KegFields, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/kegs', { body: withNulls(body, ['notes'] as const) as never, params: { header: header(commandId) } })) as Promise<Envelope<Keg>>,

  updateKeg: (id: string, body: KegFields & { version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/kegs/{id}', { params: { path: { id }, header: header(commandId) }, body: withNulls(body, ['notes'] as const) as never }),
    ) as Promise<Envelope<Keg>>,

  retireKeg: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/kegs/{id}/retire', { params: { path: { id }, header: header(commandId) }, body: { version } }),
    ) as Promise<Envelope<Keg>>,

  restoreKeg: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/kegs/{id}/restore', { params: { path: { id }, header: header(commandId) }, body: { version } }),
    ) as Promise<Envelope<Keg>>,

  reorderKegs: (ids: string[], commandId = crypto.randomUUID()) =>
    call(() => client().PUT('/api/kegs/order', { params: { header: header(commandId) }, body: { ids } })) as Promise<Envelope<Keg[]>>,

  createFill: (body: FillFields & { status?: FillStatus }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/keg-fills', { body: withNulls(body, FILL_KEYS) as never, params: { header: header(commandId) } }),
    ) as Promise<Envelope<KegFill>>,

  updateFill: (id: string, body: FillFields & { status: FillStatus; emptiedWeek?: IsoDate | null; version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/keg-fills/{id}', { params: { path: { id }, header: header(commandId) }, body: withNulls(body, FILL_UPDATE_KEYS) as never }),
    ) as Promise<Envelope<KegFill>>,

  emptyFill: (id: string, version: string, emptiedWeek: IsoDate | null = null, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/keg-fills/{id}/empty', { params: { path: { id }, header: header(commandId) }, body: { emptiedWeek, version } }),
    ) as Promise<Envelope<KegFill>>,

  deleteFill: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() =>
      client().DELETE('/api/keg-fills/{id}', { params: { path: { id }, query: { version }, header: header(commandId) } }),
    ) as Promise<Envelope<KegFill>>,

  loanKeg: (kegId: string, body: LoanFields, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/kegs/{id}/loans', { params: { path: { id: kegId }, header: header(commandId) }, body: withNulls(body, ['notes'] as const) as never }),
    ) as Promise<Envelope<KegLoan>>,

  updateLoan: (id: string, body: LoanFields & { version: string }, commandId = crypto.randomUUID()) =>
    call(() =>
      client().PUT('/api/keg-loans/{id}', { params: { path: { id }, header: header(commandId) }, body: withNulls(body, ['notes'] as const) as never }),
    ) as Promise<Envelope<KegLoan>>,

  returnLoan: (id: string, version: string, returnedOn: IsoDate | null = null, commandId = crypto.randomUUID()) =>
    call(() =>
      client().POST('/api/keg-loans/{id}/return', { params: { path: { id }, header: header(commandId) }, body: { returnedOn, version } }),
    ) as Promise<Envelope<KegLoan>>,
}
