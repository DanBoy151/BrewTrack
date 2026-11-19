import type { components } from './schema'
import { call, client } from './client'
import type { Envelope } from '../../features/brews/brewsApi'

export type HistoryEntry = components['schemas']['HistoryEntry']

/** Undo, or redo (an undo of the undo). The returned command id is what redo needs. */
export const undoCommand = (commandId: string, newCommandId: string = crypto.randomUUID()) =>
  call(() =>
    client().POST('/api/commands/{commandId}/undo', {
      params: { path: { commandId }, header: { 'X-Command-Id': newCommandId } },
    }),
  ) as Promise<Envelope<{ undoneCommandId: string; rowsReverted: number }>>

/** The change history, newest first. The log holds every module's changes, so callers filter by entity type. */
export const historyPage = (limit = 100): Promise<{ items: HistoryEntry[]; nextBefore: number | string | null }> =>
  call(() => client().GET('/api/history', { params: { query: { limit } } })) as never

export const commandHeader = (commandId: string) => ({ 'X-Command-Id': commandId })

/**
 * The generated request types list every nullable field as required, because the server's records have no optional
 * members. This fills the ones a caller left out with null so callers can leave them out.
 */
export function withNulls<T extends object, K extends string>(body: T, keys: readonly K[]): T & Record<K, unknown> {
  const filled = { ...body } as Record<string, unknown>
  for (const key of keys) filled[key] ??= null
  return filled as T & Record<K, unknown>
}
