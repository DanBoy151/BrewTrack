import type { IsoDate } from '../../shared/isoWeek'

function shift(date: IsoDate, days: number): IsoDate {
  const d = new Date(`${date}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

export interface Chain {
  proposedConditionBy: IsoDate | null
  conditionBy: IsoDate | null
  proposedBrewBy: IsoDate | null
  brewBy: IsoDate | null
}

/**
 * The deadline chain the form shows while it is being edited (the server works out the saved one the same way, V6, V21):
 * condition-by is the shipping deadline minus its lead, and brew-by is whichever condition-by applies minus its lead.
 * A date the user typed is used as it is.
 */
export function proposeChain(
  shipping: IsoDate | null,
  conditionLeadWeeks: number,
  brewLeadWeeks: number,
  manualConditionBy: IsoDate | null = null,
  manualBrewBy: IsoDate | null = null,
): Chain {
  const proposedConditionBy = shipping ? shift(shipping, -7 * conditionLeadWeeks) : null
  const conditionBy = manualConditionBy ?? proposedConditionBy
  const proposedBrewBy = conditionBy ? shift(conditionBy, -7 * brewLeadWeeks) : null
  return { proposedConditionBy, conditionBy, proposedBrewBy, brewBy: manualBrewBy ?? proposedBrewBy }
}

export const KIND_LABEL: Record<string, string> = {
  brew_by: 'Brew by',
  condition_by: 'Condition by',
  shipping_deadline: 'Ship by',
  entry_deadline: 'Entries close',
}

export const MEDAL_LABEL: Record<string, string> = { gold: 'Gold', silver: 'Silver', bronze: 'Bronze' }
