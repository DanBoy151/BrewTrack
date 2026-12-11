import { round, weight, type UnitSystem } from '../../shared/units'
import type { ChartSlice, ReportRow, Total } from './ingredientsApi'

const ML_PER_FL_OZ = 29.5735295625

/** A volume in millilitres: millilitres or litres, or US fluid ounces or gallons. */
function volumeMl(ml: number, system: UnitSystem): string {
  if (system === 'metric') return Math.abs(ml) >= 1000 ? `${round(ml / 1000, 2)} L` : `${round(ml, 1)} ml`
  const floz = ml / ML_PER_FL_OZ
  return Math.abs(floz) >= 128 ? `${round(floz / 128, 2)} gal` : `${round(floz, 1)} fl oz`
}

/**
 * One total as text in the display system (D6): grams become kg or lb, millilitres litres or gallons, and anything else
 * (packs, items) is shown in its own unit, because it cannot be converted.
 */
export function formatTotal(total: Total, system: UnitSystem): string {
  if (total.unit === 'g') {
    const m = weight(total.amount, system)
    return `${m.value} ${m.unit}`
  }
  if (total.unit === 'ml') return volumeMl(total.amount, system)
  if (total.unit === 'batch') return `${total.amount}`
  return `${round(total.amount, 2)} ${total.unit}`
}

/** All the totals of a row, one per unit, joined: a row can hold both grams and items. */
export function formatTotals(totals: readonly Total[], system: UnitSystem): string {
  return totals.length === 0 ? '—' : totals.map((t) => formatTotal(t, system)).join(' + ')
}

/** A single number to sort a row by amount: grams and millilitres first, then the other units added as they are. */
export function amountSortValue(row: ReportRow): number {
  return row.totals.reduce((sum, t) => sum + t.amount, 0)
}

export type SortKey = 'name' | 'batches' | 'amount'
export type SortDirection = 'asc' | 'desc'

export function sortRows(rows: readonly ReportRow[], key: SortKey, direction: SortDirection): ReportRow[] {
  const sign = direction === 'asc' ? 1 : -1
  const compare = (a: ReportRow, b: ReportRow): number => {
    const byName = a.name.localeCompare(b.name, undefined, { sensitivity: 'base' })
    if (key === 'name') return byName
    const primary = key === 'batches' ? a.batches - b.batches : amountSortValue(a) - amountSortValue(b)
    return primary !== 0 ? primary : byName * sign   // ties read A to Z whichever way the column runs
  }
  return [...rows].sort((a, b) => sign * compare(a, b))
}

/** The sum of a row's totals in one unit (grams for hops), or 0. */
export function totalIn(row: Pick<ReportRow, 'totals'>, unit: string): number {
  return row.totals.find((t) => t.unit === unit)?.amount ?? 0
}

/** Totals across every row, per unit, for the table's footer. */
export function grandTotals(rows: readonly ReportRow[]): Total[] {
  const sums = new Map<string, number>()
  for (const row of rows) for (const t of row.totals) sums.set(t.unit, (sums.get(t.unit) ?? 0) + t.amount)
  return [...sums].sort(([a], [b]) => a.localeCompare(b)).map(([unit, amount]) => ({ unit, amount: round(amount, 4) }))
}

// ---- Pie charts (D7) ------------------------------------------------------------------------------------------------

export const OTHER_LABEL = 'Other'

export interface Slice {
  name: string
  value: number
  /** Share of the whole, 0 to 1. */
  share: number
  other: boolean
}

/**
 * The slices to draw: largest first, with the small ones gathered under "Other". A slice keeps its own wedge when it is at least
 * `minShare` of the whole and there is room (`maxSlices`, counting Other); otherwise it goes into Other. A lone leftover stays as itself.
 */
export function pieSlices(data: readonly ChartSlice[], options: { maxSlices?: number; minShare?: number } = {}): Slice[] {
  const maxSlices = options.maxSlices ?? 8
  const minShare = options.minShare ?? 0.03
  const positive = data.filter((d) => d.value > 0).sort((a, b) => b.value - a.value || a.name.localeCompare(b.name))
  const total = positive.reduce((sum, d) => sum + d.value, 0)
  if (total === 0) return []

  const kept: ChartSlice[] = []
  const rest: ChartSlice[] = []
  for (const d of positive) (kept.length < maxSlices - 1 && d.value / total >= minShare ? kept : rest).push(d)
  if (rest.length === 1) kept.push(rest.pop()!)
  const slices: Slice[] = kept.map((d) => ({ ...d, share: d.value / total, other: false }))
  if (rest.length > 0) {
    const value = rest.reduce((sum, d) => sum + d.value, 0)
    slices.push({ name: OTHER_LABEL, value, share: value / total, other: true })
  }
  return slices
}

/**
 * Categorical colours that hold up on light and dark backgrounds (taken from the Lager Slate hues), and a neutral for Other.
 * The wedge order follows the data, so the same slice keeps a colour only within one chart.
 */
export const PIE_COLOURS = ['#2f7fb8', '#d98e1f', '#3f9a6b', '#c4533f', '#8467c2', '#2f9aa3', '#b55a8f', '#7a8f2e']
export const OTHER_COLOUR = '#8b97a8'

export interface PieOption {
  animation: boolean
  tooltip: { trigger: 'item'; formatter: (point: { dataIndex: number }) => string }
  series: {
    type: 'pie'
    radius: [string, string]
    avoidLabelOverlap: boolean
    itemStyle: { borderColor: string; borderWidth: number }
    label: { show: boolean; formatter: string; color: string }
    data: { name: string; value: number; itemStyle: { color: string } }[]
  }[]
}

/**
 * Turns slices into the chart configuration: one wedge per slice with its colour, a label of the name and share, and a tooltip with the
 * amount. The unit text is passed in so the chart follows the metric or imperial choice (D6).
 */
export function pieOption(slices: readonly Slice[], format: (value: number) => string, theme: { text: string; surface: string }): PieOption {
  let colour = 0
  return {
    animation: false,
    tooltip: { trigger: 'item', formatter: (point) => (slices[point.dataIndex] ? sliceText(slices[point.dataIndex], format) : '') },
    series: [
      {
        type: 'pie',
        radius: ['48%', '82%'],
        avoidLabelOverlap: true,
        itemStyle: { borderColor: theme.surface, borderWidth: 2 },
        // No labels round the ring: they are cut off in a narrow column, and the legend under the chart says the same in full.
        label: { show: false, formatter: '{b}\n{d}%', color: theme.text },
        data: slices.map((s) => ({
          name: s.name,
          value: s.value,
          itemStyle: { color: s.other ? OTHER_COLOUR : PIE_COLOURS[colour++ % PIE_COLOURS.length] },
        })),
      },
    ],
  }
}

/** A readable line for one slice, shared by the chart's text alternative: "Citra, 1.2 kg, 25%". */
export function sliceText(slice: Slice, format: (value: number) => string): string {
  return `${slice.name}, ${format(slice.value)}, ${Math.round(slice.share * 100)}%`
}
