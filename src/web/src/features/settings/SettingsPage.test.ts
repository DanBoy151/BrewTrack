import { screen, waitFor } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { loadSettings, mockApi, problem, renderWithApp } from '../../test/helpers'
import { server } from '../../test/setup'
import SettingsPage from './SettingsPage.vue'

async function open(overrides = {}) {
  const api = mockApi(overrides)
  const view = await renderWithApp(SettingsPage)
  await loadSettings()
  await screen.findByLabelText('Units')
  return { api, ...view }
}

const save = () => screen.getByRole('button', { name: 'Save changes' })

describe('SettingsPage', () => {
  it('shows a loading message until the settings arrive', async () => {
    mockApi()
    await renderWithApp(SettingsPage)

    expect(screen.getByText('Loading settings…')).toBeInTheDocument()
  })

  it('shows the saved values in the form', async () => {
    await open({ 'units.system': 'imperial', 'sync.interval_minutes': 90, 'time.zone': 'Australia/Sydney' })

    expect(screen.getByLabelText('Units')).toHaveValue('imperial')
    expect(screen.getByLabelText('Sync interval (minutes)')).toHaveValue(90)
    expect(screen.getByLabelText('Time zone')).toHaveValue('Australia/Sydney')
    expect(screen.getByLabelText('Gold points')).toHaveValue(3)
  })

  it('cannot be saved until something has changed', async () => {
    await open()

    expect(save()).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Discard changes' })).toBeDisabled()
  })

  it('sends only the fields that changed, with a command id, and confirms the save', async () => {
    const { api } = await open()
    const user = userEvent.setup()

    await user.selectOptions(screen.getByLabelText('Units'), 'imperial')
    await user.clear(screen.getByLabelText('Sync interval (minutes)'))
    await user.type(screen.getByLabelText('Sync interval (minutes)'), '60')
    await user.click(save())

    expect(await screen.findByRole('status')).toHaveTextContent('Settings saved.')
    expect(api.patches).toHaveLength(1)
    expect(api.patches[0].body).toEqual({ 'units.system': 'imperial', 'sync.interval_minutes': 60 })
    expect(api.patches[0].commandId).toMatch(/^[0-9a-f-]{36}$/)
    expect(save()).toBeDisabled()
  })

  it('saves a changed medal as the whole points setting', async () => {
    const { api } = await open()
    const user = userEvent.setup()

    await user.clear(screen.getByLabelText('Gold points'))
    await user.type(screen.getByLabelText('Gold points'), '5')
    await user.click(save())

    await screen.findByText('Settings saved.')
    expect(api.patches[0].body).toEqual({ 'competition.boty_points': { gold: 5, silver: 2, bronze: 1 } })
  })

  it('blocks an invalid value, names the field and sends nothing', async () => {
    const { api } = await open()
    const user = userEvent.setup()

    await user.clear(screen.getByLabelText('Default brew length (weeks)'))
    await user.type(screen.getByLabelText('Default brew length (weeks)'), '99')
    await user.click(save())

    expect(await screen.findByText('Must be a whole number from 1 to 52.')).toBeInTheDocument()
    expect(api.patches).toHaveLength(0)
    expect(screen.queryByText('Settings saved.')).not.toBeInTheDocument()
  })

  it('blocks an unknown time zone', async () => {
    const { api } = await open()
    const user = userEvent.setup()

    await user.clear(screen.getByLabelText('Time zone'))
    await user.type(screen.getByLabelText('Time zone'), 'Mars/Olympus')
    await user.click(save())

    expect(await screen.findByText(/Must be a time zone/)).toBeInTheDocument()
    expect(api.patches).toHaveLength(0)
  })

  it('shows the server\'s message against the field when the server refuses', async () => {
    await open()
    server.use(
      http.patch('*/api/settings', () =>
        problem(400, 'VALIDATION_FAILED', 'Validation failed', { errors: { 'units.system': ['Server says no.'] } }),
      ),
    )
    const user = userEvent.setup()

    await user.selectOptions(screen.getByLabelText('Units'), 'imperial')
    await user.click(save())

    expect(await screen.findByText('Server says no.')).toBeInTheDocument()
  })

  it('says nothing was saved when the server cannot be reached', async () => {
    await open()
    server.use(http.patch('*/api/settings', () => HttpResponse.error()))
    const user = userEvent.setup()

    await user.selectOptions(screen.getByLabelText('Units'), 'imperial')
    await user.click(save())

    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach BrewTrack, so nothing was saved.')
  })

  it('shows a general failure that has no field errors', async () => {
    await open()
    server.use(http.patch('*/api/settings', () => problem(409, 'COMMAND_ALREADY_APPLIED', 'Command already applied')))
    const user = userEvent.setup()

    await user.selectOptions(screen.getByLabelText('Units'), 'imperial')
    await user.click(save())

    expect(await screen.findByRole('alert')).toHaveTextContent('Command already applied')
  })

  it('puts the saved values back when changes are discarded', async () => {
    await open()
    const user = userEvent.setup()

    await user.selectOptions(screen.getByLabelText('Units'), 'imperial')
    expect(save()).toBeEnabled()
    await user.click(screen.getByRole('button', { name: 'Discard changes' }))

    expect(screen.getByLabelText('Units')).toHaveValue('metric')
    await waitFor(() => expect(save()).toBeDisabled())
  })

  it('clears an old error message when the form is fixed and saved', async () => {
    await open()
    const user = userEvent.setup()
    await user.clear(screen.getByLabelText('Sync interval (minutes)'))
    await user.type(screen.getByLabelText('Sync interval (minutes)'), '1')
    await user.click(save())
    expect(await screen.findByText('Must be a whole number from 5 to 1440.')).toBeInTheDocument()

    await user.clear(screen.getByLabelText('Sync interval (minutes)'))
    await user.type(screen.getByLabelText('Sync interval (minutes)'), '30')
    await user.click(save())

    await screen.findByText('Settings saved.')
    expect(screen.queryByText('Must be a whole number from 5 to 1440.')).not.toBeInTheDocument()
  })
})
