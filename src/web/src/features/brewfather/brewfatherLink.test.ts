import { fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { createPinia, setActivePinia, type Pinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useStatusStore } from '../../app/statusStore'
import { mockBrewfatherApi, type BfMock } from '../../test/bfMock'
import { mockApi, type MockApi } from '../../test/helpers'
import { useSettingsStore } from '../settings/settingsStore'
import type { Brew, Fermenter } from '../brews/brewsApi'
import BrewBlock from '../brews/BrewBlock.vue'
import BrewEditorPanel from '../brews/BrewEditorPanel.vue'
import BrewfatherPicker from './BrewfatherPicker.vue'

let status: MockApi
let bf: BfMock
let pinia: Pinia

const healthy = { id: 'brewfather', name: 'Brewfather', state: 'healthy', lastSuccessAt: '2026-11-18T07:00:00Z', lastError: null, syncing: false, lastAttemptAt: '2026-11-18T07:00:00Z' }

const bucket: Fermenter = {
  id: 'f1', name: 'Bucket A', type: 'bucket', capacityL: 25, pressureCapable: false, tempControlled: false, sortOrder: 0, notes: null, retiredAt: null, version: '1',
}

const brew = (over: Partial<Brew> = {}): Brew => ({
  id: 'b1', name: 'Pale Ale', style: null, colour: '#3F6BB5', fermenterId: 'f1', startWeek: '2026-11-23', durationWeeks: 3, endWeek: '2026-12-14', volumeL: 20,
  notes: null, source: 'planned', bfBatchId: null, bfRecipeId: null, isDone: false, deletedAt: null, version: '1', ...over,
})

beforeEach(async () => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-11-18T09:00:00Z'))
  pinia = createPinia()
  setActivePinia(pinia)
  status = mockApi()
  status.providers = [{ ...healthy }]
  bf = mockBrewfatherApi(status)
  await useSettingsStore().load()
  await useStatusStore().refresh()
})

afterEach(() => vi.useRealTimers())

describe('the picker', () => {
  function pick(kind: 'batch' | 'recipe', currentBrewId: string | null = null) {
    const result = render(BrewfatherPicker, { props: { kind, currentBrewId }, global: { plugins: [pinia] } })
    return { ...result, user: userEvent.setup() }
  }

  it('lists the cached batches with number, status, date and style, and says how old the copy is', async () => {
    bf.addBatch('Winter Stout', { status: 'Conditioning', styleName: 'Imperial Stout', brewDate: '2026-10-04' })
    bf.addBatch('House Pale')
    pick('batch')

    const items = await screen.findAllByRole('listitem')
    expect(items.map((i) => i.textContent)).toEqual([expect.stringContaining('#182 House Pale'), expect.stringContaining('#181 Winter Stout')])
    expect(items[1]).toHaveTextContent('Conditioning · 2026-10-04 · Imperial Stout')
    expect(screen.getByText('Copy from Brewfather 2 hours ago.')).toBeInTheDocument()
  })

  it('searches the copy after a short pause and says when nothing matches', async () => {
    bf.addBatch('Winter Stout')
    bf.addBatch('House Pale')
    const { user } = pick('batch')
    await screen.findAllByRole('listitem')

    await user.type(screen.getByLabelText('Search batchs'), 'stout')
    await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(1))
    expect(screen.getByRole('button', { name: /Winter Stout/ })).toBeInTheDocument()

    await user.clear(screen.getByLabelText('Search batchs'))
    await user.type(screen.getByLabelText('Search batchs'), 'zzz')
    expect(await screen.findByText('Nothing matches.')).toBeInTheDocument()
  })

  it('chooses a batch, giving its id and a label', async () => {
    const stout = bf.addBatch('Winter Stout')
    const { user, emitted } = pick('batch')

    await user.click(await screen.findByRole('button', { name: /Winter Stout/ }))

    expect(emitted().choose).toEqual([[{ id: stout.id, label: '#181 Winter Stout' }]])
  })

  it('will not offer a batch that belongs to another brew, but does offer the one this brew already has', async () => {
    const taken = bf.addBatch('Taken')
    taken.brewId = 'other'
    taken.brewName = 'Other brew'
    const mine = bf.addBatch('Mine')
    mine.brewId = 'b1'
    mine.brewName = 'This brew'
    pick('batch', 'b1')

    expect(await screen.findByRole('button', { name: /Taken/ })).toBeDisabled()
    expect(screen.getByText('already on the brew list as Other brew')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Mine/ })).toBeEnabled()
  })

  it('groups recipes by style, and opens a style to show the recipes in it', async () => {
    const ipa = bf.addRecipe('West Coast IPA', { styleName: 'American IPA', abv: 6.5 })
    bf.addRecipe('Hazy IPA', { styleName: 'American IPA' })
    bf.addRecipe('Dry Stout', { styleName: 'Irish Stout' })
    bf.addRecipe('Mystery', { styleName: null })
    const { user, emitted } = pick('recipe')

    const heads = await screen.findAllByRole('button', { expanded: false })
    expect(heads.map((h) => h.textContent)).toEqual(['▸American IPA2 recipes', '▸Irish Stout1 recipe', '▸No style1 recipe'])
    expect(screen.queryByRole('button', { name: /West Coast IPA/ })).not.toBeInTheDocument()   // closed until the style is chosen

    await user.click(screen.getByRole('button', { name: /American IPA/ }))
    const list = within(screen.getByRole('list', { name: 'American IPA recipes' }))
    expect(list.getAllByRole('button').map((b) => b.textContent)).toEqual([expect.stringContaining('West Coast IPA'), expect.stringContaining('Hazy IPA')])
    expect(screen.queryByRole('button', { name: /Dry Stout/ })).not.toBeInTheDocument()
    await user.click(list.getByRole('button', { name: /West Coast IPA/ }))

    expect(emitted().choose).toEqual([[{ id: ipa.id, label: 'West Coast IPA' }]])
  })

  it('closes a style again when it is chosen a second time', async () => {
    bf.addRecipe('West Coast IPA')
    const { user } = pick('recipe')

    const head = await screen.findByRole('button', { name: /American IPA/ })
    await user.click(head)
    expect(head).toHaveAttribute('aria-expanded', 'true')
    await user.click(head)
    expect(head).toHaveAttribute('aria-expanded', 'false')
    expect(screen.queryByRole('button', { name: /West Coast IPA/ })).not.toBeInTheDocument()
  })

  it('shows the newest ten batches, and a More button adds the next ten and so on', async () => {
    for (let n = 1; n <= 25; n++) bf.addBatch(`Beer ${n}`)   // batch numbers 181 to 205
    const { user } = pick('batch')

    expect(await screen.findAllByRole('listitem')).toHaveLength(10)
    expect(screen.getByText('#205 Beer 25')).toBeInTheDocument()
    expect(screen.queryByText('#195 Beer 15')).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'More' }))
    await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(20))
    expect(screen.getByText('#195 Beer 15')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'More' }))
    await waitFor(() => expect(screen.getAllByRole('listitem')).toHaveLength(25))
    expect(screen.getByText('#181 Beer 1')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'More' })).not.toBeInTheDocument()   // that was all of them
  })

  it('has no More button when ten or fewer batches match', async () => {
    for (let n = 1; n <= 10; n++) bf.addBatch(`Beer ${n}`)
    pick('batch')

    expect(await screen.findAllByRole('listitem')).toHaveLength(10)
    expect(screen.queryByRole('button', { name: 'More' })).not.toBeInTheDocument()
  })

  it('says there is nothing to choose from when Brewfather is not set up', async () => {
    status.providers = [{ ...healthy, state: 'unconfigured', lastSuccessAt: null }]
    await useStatusStore().refresh()
    pick('batch')

    expect(await screen.findByText('Brewfather is not set up, so there is nothing to choose from.')).toBeInTheDocument()
  })

  it('still works from the copy while Brewfather is down', async () => {
    status.providers = [{ ...healthy, state: 'down' }]
    await useStatusStore().refresh()
    bf.addBatch('Winter Stout')
    pick('batch')

    expect(await screen.findByRole('button', { name: /Winter Stout/ })).toBeEnabled()
  })

  it('closes with Escape and the close button', async () => {
    const { user, emitted } = pick('batch')
    await screen.findByRole('dialog')

    await fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' })
    await user.click(screen.getByRole('button', { name: 'Close' }))

    expect(emitted().close).toHaveLength(2)
  })
})

describe('linking a brew in the editor', () => {
  async function edit(over: Partial<Brew> = {}) {
    const result = render(BrewEditorPanel, {
      props: { brew: brew(over), fermenters: [bucket], allBrews: [], defaultDuration: 3, currentWeek: '2026-11-16', suggestedColour: '#E9A23B' },
      global: { plugins: [pinia] },
    })
    return { ...result, user: userEvent.setup() }
  }

  it('shows no link at first and offers to link a batch or a recipe', async () => {
    await edit()

    const box = screen.getByRole('group', { name: 'Brewfather' })
    expect(within(box).getAllByText('Not linked')).toHaveLength(2)
    expect(within(box).getByRole('button', { name: 'Link a batch…' })).toBeInTheDocument()
    expect(within(box).getByRole('button', { name: 'Link a recipe…' })).toBeInTheDocument()
  })

  it('links a batch chosen in the picker, saves it with the brew, and shows its name', async () => {
    bf.addBatch('Winter Stout')
    const { user, emitted } = await edit()

    await user.click(screen.getByRole('button', { name: 'Link a batch…' }))
    await user.click(await screen.findByRole('button', { name: /#181 Winter Stout/ }))

    expect(screen.queryByRole('dialog', { name: /Choose a Brewfather/ })).not.toBeInTheDocument()
    expect(screen.getByTestId('linked-batch')).toHaveTextContent('#181 Winter Stout')
    await user.click(screen.getByRole('button', { name: 'Done' }))
    expect((emitted().save[0] as [Record<string, unknown>])[0]).toMatchObject({ bfBatchId: 'bf-1', bfRecipeId: null })
  })

  it('links a recipe and can change or unlink either', async () => {
    bf.addRecipe('West Coast IPA')
    bf.addRecipe('Porter')
    const { user, emitted } = await edit()

    await user.click(screen.getByRole('button', { name: 'Link a recipe…' }))
    await user.click(await screen.findByRole('button', { name: /American IPA/ }))
    await user.click(await screen.findByRole('button', { name: /West Coast IPA/ }))
    expect(screen.getByTestId('linked-recipe')).toHaveTextContent('West Coast IPA')

    await user.click(screen.getByRole('button', { name: 'Change…' }))
    await user.click(await screen.findByRole('button', { name: /American IPA/ }))
    await user.click(await screen.findByRole('button', { name: /Porter/ }))
    expect(screen.getByTestId('linked-recipe')).toHaveTextContent('Porter')

    await user.click(screen.getByRole('button', { name: 'Unlink the recipe' }))
    expect(screen.queryByTestId('linked-recipe')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Done' }))
    expect((emitted().save[0] as [Record<string, unknown>])[0]).toMatchObject({ bfRecipeId: null })
  })

  it('looks up the names of a brew that is already linked', async () => {
    const batch = bf.addBatch('Winter Stout')
    const recipe = bf.addRecipe('Imperial Stout')
    await edit({ bfBatchId: batch.id, bfRecipeId: recipe.id })

    expect(await screen.findByText('#181 Winter Stout')).toBeInTheDocument()
    expect(await screen.findByText('Imperial Stout')).toBeInTheDocument()
  })

  it('has no View buttons in the editor: a linked batch or recipe is viewed from the brew on the calendar', async () => {
    const batch = bf.addBatch('Winter Stout')
    const recipe = bf.addRecipe('Imperial Stout')
    await edit({ bfBatchId: batch.id, bfRecipeId: recipe.id })
    await screen.findByText('#181 Winter Stout')

    expect(screen.queryByRole('button', { name: 'View' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Unlink the batch' })).toBeInTheDocument()
  })

  it('closes without saving when the user presses outside it, dropping what was typed', async () => {
    const { user, emitted } = await edit()
    await user.type(screen.getByLabelText('Name'), ' changed')
    await new Promise((resolve) => setTimeout(resolve, 5))   // the outside listener starts just after the panel opens

    await fireEvent.pointerDown(document.body)

    expect(emitted().close).toHaveLength(1)
    expect(emitted().save).toBeUndefined()
  })

  it('does not close when the press is inside it, or inside the picker opened from it', async () => {
    bf.addBatch('Winter Stout')
    const { user, emitted } = await edit()
    await new Promise((resolve) => setTimeout(resolve, 5))

    await fireEvent.pointerDown(screen.getByLabelText('Name'))
    await user.click(screen.getByRole('button', { name: 'Link a batch…' }))
    await fireEvent.pointerDown(await screen.findByRole('dialog', { name: /Choose a Brewfather batch/ }))

    expect(emitted().close).toBeUndefined()
  })

  it('says so when the linked batch is no longer in the copy, and the link can still be removed', async () => {
    const { user, emitted } = await edit({ bfBatchId: 'gone-from-brewfather' })

    expect(await screen.findByText('a batch that is no longer in the Brewfather copy')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Unlink the batch' }))
    await user.click(screen.getByRole('button', { name: 'Done' }))
    expect((emitted().save[0] as [Record<string, unknown>])[0]).toMatchObject({ bfBatchId: null })
  })

  it('keeps an existing link when other fields are edited', async () => {
    const batch = bf.addBatch('Winter Stout')
    const { user, emitted } = await edit({ bfBatchId: batch.id })
    await screen.findByText('#181 Winter Stout')

    await user.clear(screen.getByLabelText('Name'))
    await user.type(screen.getByLabelText('Name'), 'Renamed')
    await user.click(screen.getByRole('button', { name: 'Done' }))

    expect((emitted().save[0] as [Record<string, unknown>])[0]).toMatchObject({ name: 'Renamed', bfBatchId: batch.id })
  })

  it('cancelling the changes puts the link back as it was', async () => {
    const batch = bf.addBatch('Winter Stout')
    const { user, emitted } = await edit({ bfBatchId: batch.id })
    await screen.findByText('#181 Winter Stout')

    await user.click(screen.getByRole('button', { name: 'Unlink the batch' }))
    await user.click(screen.getByRole('button', { name: 'Cancel changes' }))

    expect(emitted().cancelChanges).toHaveLength(1)
    expect(await screen.findByTestId('linked-batch')).toHaveTextContent('#181 Winter Stout')   // the link and its name are back
  })
})

describe('a brew on the calendar', () => {
  const base = { start: 2, duration: 3, weekCount: 12, lane: 0, kind: '12w' as const, position: 'Bucket A, weeks 48 to 50' }
  const linkedBrew = { id: 'b1', name: 'Hazy IPA', style: 'American IPA', colour: '#3F6BB5', isDone: false, bfBatchId: 'bf-1', bfRecipeId: 'rc-1', bfBatchStatus: 'Fermenting' }

  it('shows the status of its linked batch', () => {
    render(BrewBlock, { props: { ...base, brew: linkedBrew } })

    expect(screen.getByTestId('bf-status')).toHaveTextContent('Fermenting')
    expect(screen.getByRole('gridcell')).toHaveAccessibleName(/Brewfather: Fermenting/)
  })

  it('shows no status when nothing is linked', () => {
    render(BrewBlock, { props: { ...base, brew: { ...linkedBrew, bfBatchId: null, bfRecipeId: null, bfBatchStatus: null } } })

    expect(screen.queryByTestId('bf-status')).not.toBeInTheDocument()
  })

  it('offers View batch and View recipe in its menu when they are linked', async () => {
    const { emitted } = render(BrewBlock, { props: { ...base, brew: linkedBrew } })
    const user = userEvent.setup()

    await user.click(screen.getByRole('button', { name: 'Brew actions' }))
    await user.click(screen.getByRole('menuitem', { name: 'View batch' }))
    await user.click(screen.getByRole('button', { name: 'Brew actions' }))
    await user.click(screen.getByRole('menuitem', { name: 'View recipe' }))

    expect(emitted().viewBatch).toHaveLength(1)
    expect(emitted().viewRecipe).toHaveLength(1)
  })

  it('leaves out View batch and View recipe from the menu when they are not linked', async () => {
    render(BrewBlock, { props: { ...base, brew: { ...linkedBrew, bfBatchId: 'bf-1', bfRecipeId: null } } })
    const user = userEvent.setup()

    await user.click(screen.getByRole('button', { name: 'Brew actions' }))

    expect(screen.getByRole('menuitem', { name: 'View batch' })).toBeInTheDocument()
    expect(screen.queryByRole('menuitem', { name: 'View recipe' })).not.toBeInTheDocument()
  })
})
