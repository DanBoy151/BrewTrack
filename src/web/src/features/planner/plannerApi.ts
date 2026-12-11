import { call, client } from '../../shared/api/client'
import type { components } from '../../shared/api/schema'

export type PlanBrew = components['schemas']['PlanBrewDto']
export type PlanBrews = components['schemas']['PlanBrewsDto']
export type PlanRow = components['schemas']['PlanRow']
export type PlanUse = components['schemas']['PlanUse']
export type StockName = components['schemas']['StockNameDto']
export type Requirements = components['schemas']['RequirementsDto']

/** The order planner's reads. They use the Brewfather copy, so they work while Brewfather is down. */
export const plannerApi = {
  brews: (): Promise<PlanBrews> => call(() => client().GET('/api/planning/brews')),

  requirements: (brewIds: string[]): Promise<Requirements> =>
    call(() => client().GET('/api/planning/requirements', { params: { query: { brewId: brewIds } } })),
}
