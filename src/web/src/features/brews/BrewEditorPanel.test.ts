import { render, screen, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it } from 'vitest'
import { mockApi } from '../../test/helpers'
import { useSettingsStore } from '../settings/settingsStore'
import type { Brew, Fermenter } from './brewsApi'
import BrewEditorPanel, { type EditorDraft } from './BrewEditorPanel.vue'

const bucket: Fermenter = {
  id: 'f1', name: 'Bucket A', type: 'bucket', capacityL: 25, pressureCapable: false, tempControlled: false,
  sortOrder: 0, notes: null, retiredAt: null, version: '1',
}
const conical: Fermenter = { ...bucket, id: 'f2', name: 'Conical 1', type: 'conical', capacityL: 60, sortOrder: 1 }

function brew(over: Partial<Brew> = {}): Brew {
  return {
    id: 'b1', name: 'Pale Ale', style: 'Best Bitter', colour: '#3F6BB5', fermenterId: 'f1', startWeek: '2026-11-23',
    durationWeeks: 3, endWeek: '2026-12-14', volumeL: 20, notes: 'Dry hop on day 4', source: 'planned', bfBatchId: null,
    bfRecipeId: null, isDone: false, deletedAt: null, version: '1', ...over,
  }
}

async function open(props: Partial<InstanceType<typeof BrewEditorPanel>['$props']> = {}, units: 'metric' | 'imperial' = 'metric') {
  setActivePinia(createPinia())
  mockApi({ 'units.system': units })
  await useSettingsStore().load()
  const result = render(BrewEditorPanel, {
    props: {
      brew: brew(), fermenters: [bucket, conical], allBrews: [], defaultDuration: 3, currentWeek: '2026-11-16',
      suggestedColour: '#E9A23B', ...props,
    },
    global: { plugins: [] },
  })
  return { ...result, user: userEvent.setup() }
}

beforeEach(() => {
  setActivePinia(createPinia())
})

describe('editing a brew', () => {
  it('shows the brew in the fields, with the derived end week labelled package by', async () => {
    await open()

    expect(screen.getByLabelText('Name')).toHaveValue('Pale Ale')
    expect(screen.getByLabelText('Style')).toHaveValue('Best Bitter')
    expect(screen.getByLabelText('Fermenter')).toHaveValue('f1')
    expect(screen.getByTestId('start-week')).toHaveTextContent('W48')
    expect(screen.getByTestId('duration')).toHaveTextContent('3 weeks')
    expect(screen.getByTestId('ends')).toHaveTextContent('Ends Sun 13 Dec 2026 (package by)')
    expect(screen.getByLabelText('Volume (L)')).toHaveValue('20')
    expect(screen.getByLabelText('Notes')).toHaveValue('Dry hop on day 4')
  })

  it('moves the start week with the stepper and keeps it a Monday', async () => {
    const { user } = await open()

    await user.click(screen.getByRole('button', { name: 'Next week' }))
    expect(screen.getByTestId('start-week')).toHaveTextContent('W49')
    await user.click(screen.getByRole('button', { name: 'Previous week' }))
    await user.click(screen.getByRole('button', { name: 'Previous week' }))
    expect(screen.getByTestId('start-week')).toHaveTextContent('W47')
  })

  it('snaps a picked date to the Monday of its week', async () => {
    const { user, emitted } = await open()
    const picker = screen.getByLabelText('Pick a week')

    await user.clear(picker)
    await user.type(picker, '2026-12-31')   // a Thursday in ISO week 53

    expect(screen.getByTestId('start-week')).toHaveTextContent('W53')
    const last = (emitted().draft as EditorDraft[][]).at(-1)![0]
    expect(last.startWeek).toBe('2026-12-28')
  })

  it('steps the duration up and down but never below one week', async () => {
    const { user } = await open({ brew: brew({ durationWeeks: 2, endWeek: '2026-12-07' }) })

    await user.click(screen.getByRole('button', { name: 'Shorter' }))
    expect(screen.getByTestId('duration')).toHaveTextContent('1 week')
    expect(screen.getByRole('button', { name: 'Shorter' })).toBeDisabled()
    await user.click(screen.getByRole('button', { name: 'Longer' }))
    expect(screen.getByTestId('duration')).toHaveTextContent('2 weeks')
    expect(screen.getByTestId('ends')).toHaveTextContent('Ends Sun 6 Dec 2026')
  })

  it('shows the end week across the year boundary', async () => {
    await open({ brew: brew({ startWeek: '2026-12-28', durationWeeks: 2, endWeek: '2027-01-11' }) })

    expect(screen.getByTestId('start-week')).toHaveTextContent('W53')
    expect(screen.getByTestId('ends')).toHaveTextContent('Ends Sun 10 Jan 2027')
  })

  it('choosing Unscheduled clears the slot and hides the week fields', async () => {
    const { user, emitted } = await open()

    await user.selectOptions(screen.getByLabelText('Fermenter'), 'Unscheduled')

    expect(screen.queryByTestId('start-week')).not.toBeInTheDocument()
    expect(screen.queryByTestId('duration')).not.toBeInTheDocument()
    const last = (emitted().draft as EditorDraft[][]).at(-1)![0]
    expect([last.fermenterId, last.startWeek, last.durationWeeks]).toEqual([null, null, null])
  })

  it('choosing a fermenter again asks for a start week, defaulting to the current week and duration', async () => {
    const { user } = await open({ brew: brew({ fermenterId: null, startWeek: null, durationWeeks: null, endWeek: null }), defaultDuration: 4 })
    expect(screen.queryByTestId('start-week')).not.toBeInTheDocument()

    await user.selectOptions(screen.getByLabelText('Fermenter'), 'Conical 1')

    expect(screen.getByTestId('start-week')).toHaveTextContent('W47')   // the week of Monday 16 November
    expect(screen.getByTestId('duration')).toHaveTextContent('4 weeks')
  })

  it('only offers active fermenters', async () => {
    await open({ fermenters: [bucket] })

    expect(within(screen.getByLabelText('Fermenter')).getAllByRole('option').map((o) => o.textContent)).toEqual(['Unscheduled', 'Bucket A'])
  })

  it('warns live about an overlap and updates as the slot changes', async () => {
    const saison = brew({ id: 'b2', name: 'Saison', startWeek: '2026-12-07', durationWeeks: 2, endWeek: '2026-12-21' })
    const { user } = await open({ allBrews: [brew(), saison] })
    // 23 Nov plus 3 weeks ends on 14 Dec, so it overlaps Saison, which starts on 7 Dec.
    expect(screen.getByTestId('overlap-notice')).toHaveTextContent('Overlaps Saison in Bucket A (W50)')

    await user.click(screen.getByRole('button', { name: 'Shorter' }))   // now ends 7 Dec, adjacent
    expect(screen.queryByTestId('overlap-notice')).not.toBeInTheDocument()
  })

  it('does not count itself, or brews in another fermenter, as an overlap', async () => {
    await open({ allBrews: [brew(), brew({ id: 'b3', name: 'Elsewhere', fermenterId: 'f2' })] })

    expect(screen.queryByTestId('overlap-notice')).not.toBeInTheDocument()
  })
})

describe('saving', () => {
  it('Done saves every field as one change in metric units', async () => {
    const { user, emitted } = await open()

    await user.clear(screen.getByLabelText('Name'))
    await user.type(screen.getByLabelText('Name'), 'Pale Ale v2')
    await user.clear(screen.getByLabelText('Volume (L)'))
    await user.type(screen.getByLabelText('Volume (L)'), '23.5')
    await user.click(screen.getByRole('button', { name: 'Done' }))

    expect(emitted().save).toEqual([[{
      name: 'Pale Ale v2', style: 'Best Bitter', colour: '#3F6BB5', volumeL: 23.5, notes: 'Dry hop on day 4',
      fermenterId: 'f1', startWeek: '2026-11-23', durationWeeks: 3, bfBatchId: null, bfRecipeId: null,
    }]])
  })

  it('shows volume in gallons for imperial users and saves litres', async () => {
    const { user, emitted } = await open({}, 'imperial')

    expect(screen.getByLabelText('Volume (gal)')).toHaveValue('5.28')   // 20 L
    await user.clear(screen.getByLabelText('Volume (gal)'))
    await user.type(screen.getByLabelText('Volume (gal)'), '5')
    await user.click(screen.getByRole('button', { name: 'Done' }))

    expect((emitted().save as { volumeL: number }[][])[0][0].volumeL).toBe(18.93)
  })

  it('a name is required and nothing is saved without one', async () => {
    const { user, emitted } = await open()

    await user.clear(screen.getByLabelText('Name'))
    await user.click(screen.getByRole('button', { name: 'Done' }))

    expect(screen.getByText('Name is required.')).toBeInTheDocument()
    expect(screen.getByLabelText('Name')).toHaveAttribute('aria-invalid', 'true')
    expect(emitted().save).toBeUndefined()
  })

  it('a volume must be a number above zero, and may be left empty', async () => {
    const { user, emitted } = await open()
    const volume = screen.getByLabelText('Volume (L)')

    await user.clear(volume)
    await user.type(volume, 'lots')
    await user.click(screen.getByRole('button', { name: 'Done' }))
    expect(screen.getByText('Volume must be a number above 0.')).toBeInTheDocument()
    expect(emitted().save).toBeUndefined()

    await user.clear(volume)
    await user.click(screen.getByRole('button', { name: 'Done' }))
    expect((emitted().save as { volumeL: null }[][])[0][0].volumeL).toBeNull()
  })

  it('blank style and notes are saved as null', async () => {
    const { user, emitted } = await open()

    await user.clear(screen.getByLabelText('Style'))
    await user.clear(screen.getByLabelText('Notes'))
    await user.click(screen.getByRole('button', { name: 'Done' }))

    const saved = (emitted().save as { style: null; notes: null }[][])[0][0]
    expect([saved.style, saved.notes]).toEqual([null, null])
  })

  it('closing an edited brew keeps the edit (it was already previewed), without a discard dialog', async () => {
    const { user, emitted } = await open()

    await user.type(screen.getByLabelText('Style'), ' 2')
    await user.click(screen.getByRole('button', { name: 'Close' }))

    expect(emitted().save).toHaveLength(1)
    expect(emitted().close).toBeUndefined()
  })

  it('closing without changes just closes', async () => {
    const { user, emitted } = await open()

    await user.click(screen.getByRole('button', { name: 'Close' }))

    expect(emitted().close).toHaveLength(1)
    expect(emitted().save).toBeUndefined()
  })

  it('Escape closes like the close button', async () => {
    const { user, emitted } = await open()

    await user.keyboard('{Escape}')

    expect(emitted().close).toHaveLength(1)
  })

  it('Cancel changes reverts the draft and tells the calendar to drop the preview', async () => {
    const { user, emitted } = await open()
    await user.type(screen.getByLabelText('Style'), ' 2')

    await user.click(screen.getByRole('button', { name: 'Cancel changes' }))

    expect(screen.getByLabelText('Style')).toHaveValue('Best Bitter')
    expect(emitted().cancelChanges).toHaveLength(1)
    expect(emitted().draft).toContainEqual([null])   // the calendar is told to drop the preview
    expect(emitted().save).toBeUndefined()
  })

  it('Cancel changes is disabled until something has changed', async () => {
    const { user } = await open()
    expect(screen.getByRole('button', { name: 'Cancel changes' })).toBeDisabled()

    await user.type(screen.getByLabelText('Style'), 'x')

    expect(screen.getByRole('button', { name: 'Cancel changes' })).toBeEnabled()
  })

  it('offers delete and duplicate for an existing brew', async () => {
    const { user, emitted } = await open()

    await user.click(screen.getByRole('button', { name: 'Duplicate' }))
    await user.click(screen.getByRole('button', { name: 'Delete' }))

    expect(emitted().duplicate).toHaveLength(1)
    expect(emitted().delete).toHaveLength(1)
  })

  it('says the Brewfather link arrives later', async () => {
    await open()

    expect(screen.getByText(/Brewfather link: available after stage 3/)).toBeInTheDocument()
  })
})

describe('creating a brew', () => {
  async function openNew(prefill?: { fermenterId?: string; startWeek?: string; durationWeeks?: number }) {
    return open({ brew: null, prefill })
  }

  it('starts as New brew with the name selected, and the suggested colour', async () => {
    await openNew()

    const name = screen.getByLabelText('Name') as HTMLInputElement
    expect(name).toHaveValue('New brew')
    expect(screen.getByRole('dialog')).toHaveAccessibleName('New brew')
    expect(screen.getByRole('button', { name: 'Colour #E9A23B' })).toBeInTheDocument()
    await Promise.resolve()
    expect(name).toHaveFocus()
  })

  it('has no delete or duplicate before the brew exists', async () => {
    await openNew()

    expect(screen.queryByRole('button', { name: 'Delete' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Duplicate' })).not.toBeInTheDocument()
  })

  it('is prefilled from the cell that was clicked', async () => {
    await openNew({ fermenterId: 'f2', startWeek: '2026-12-07', durationWeeks: 3 })

    expect(screen.getByLabelText('Fermenter')).toHaveValue('f2')
    expect(screen.getByTestId('start-week')).toHaveTextContent('W50')
    expect(screen.getByTestId('duration')).toHaveTextContent('3 weeks')
  })

  it('with no slot it creates an unscheduled brew', async () => {
    const { user, emitted } = await openNew()

    await user.click(screen.getByRole('button', { name: 'Done' }))

    expect(emitted().save).toEqual([[{
      name: 'New brew', style: null, colour: '#E9A23B', volumeL: null, notes: null,
      fermenterId: null, startWeek: null, durationWeeks: null, bfBatchId: null, bfRecipeId: null,
    }]])
  })

  it('closing a brew that was never created discards it', async () => {
    const { user, emitted } = await openNew()
    await user.clear(screen.getByLabelText('Name'))
    await user.type(screen.getByLabelText('Name'), 'Typed something')

    await user.click(screen.getByRole('button', { name: 'Close' }))

    expect(emitted().close).toHaveLength(1)
    expect(emitted().save).toBeUndefined()
  })

  it('reports the draft as it changes so the calendar can preview it', async () => {
    const { user, emitted } = await openNew({ fermenterId: 'f1', startWeek: '2026-11-23', durationWeeks: 2 })

    await user.click(screen.getByRole('button', { name: 'Longer' }))

    const drafts = (emitted().draft as EditorDraft[][]).map((d) => d[0].durationWeeks)
    expect(drafts.at(-1)).toBe(3)
  })

  it('is a bottom sheet or side panel dialog, labelled for screen readers', async () => {
    await openNew()

    expect(screen.getByRole('dialog')).toBeInTheDocument()
  })
})
