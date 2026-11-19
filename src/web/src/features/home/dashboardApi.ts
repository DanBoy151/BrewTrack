import { call, client } from '../../shared/api/client'
import type { components } from '../../shared/api/schema'

type Schemas = components['schemas']

export type Dashboard = Schemas['DashboardResponse']
export type KegsWidget = Schemas['KegsWidget']
export type EmptySoon = Schemas['EmptySoonDto']
export type CompetitionsWidget = Schemas['CompetitionsWidget']
export type CurrentBatch = Schemas['CurrentBatchDto']
export type Deadline = Schemas['DeadlineMarker']

/** One widget's data, or the reason it could not be built. The other widgets are not affected. */
export interface Section<T> {
  state: string
  data: T | null
  error: string | null
}

export const dashboardApi = {
  get: (): Promise<Dashboard> => call(() => client().GET('/api/dashboard')),
}

/** A section is usable when the server built it. */
export function isOk<T>(section: Section<T>): section is Section<T> & { data: T } {
  return section.state === 'ok' && section.data !== null
}
