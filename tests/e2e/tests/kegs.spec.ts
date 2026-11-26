import { expect, test } from '@playwright/test'
import { cleanUp, createFill, createKeg, kegRow, openKegs, trackKeg, unique, week } from './kegs-helpers'

test.afterEach(({ request }) => cleanUp(request))

// Stage 2 journeys for the keg grid (Implementation Plan, section 5). Desktop, with the mouse. The tablet ones are in kegs-tablet.spec.ts.

test('add a keg, record a fill, loan the keg out and see it all in the grid', async ({ page, request }) => {
  const name = unique('Keg')
  await openKegs(page)

  // Add the keg from the manager.
  await page.getByRole('button', { name: 'Kegs…' }).click()
  const manager = page.getByRole('dialog', { name: 'Kegs' })
  await manager.getByRole('button', { name: '＋ Add keg' }).click()
  const form = page.getByRole('dialog', { name: 'Add keg' })   // the form is its own popup on top of the manager
  await form.getByLabel('Name').fill(name)
  await form.getByLabel('Type').fill('corny ball-lock')
  await form.getByRole('button', { name: 'Save' }).click()
  await expect(manager.getByText(name, { exact: true })).toBeVisible()
  const keg = await trackKeg(request, name)
  await manager.getByRole('button', { name: 'Close' }).click()
  await expect(kegRow(page, name)).toBeVisible()

  // Record a fill in this week (the second column), which the grid shows as newly filled.
  await kegRow(page, name).getByRole('button', { name: /week \d+, empty/ }).nth(1).click()
  const fill = page.getByRole('dialog', { name: 'New fill' })
  await fill.getByLabel('Beer name').fill('Winter Stout')
  await fill.getByRole('radio', { name: 'Filled' }).check()
  await fill.getByRole('button', { name: 'Add fill' }).click()
  await expect(kegRow(page, name).getByRole('button', { name: /newly filled with Winter Stout/ })).toBeVisible()

  // Loan it out.
  await kegRow(page, name).getByRole('button', { name: `${name} details` }).click()
  await page.getByRole('dialog', { name: `${name} details` }).getByRole('button', { name: 'Loan out…' }).click()
  const loan = page.getByRole('dialog', { name: 'Loan keg' })
  await loan.getByLabel('Borrower').fill('Sam')
  await loan.getByRole('button', { name: 'Loan out' }).click()
  await expect(kegRow(page, name).getByRole('button', { name: 'On loan: Sam' })).toBeVisible()

  // The API agrees.
  const fills = (await (await request.get(`/api/kegs/${keg.id}/fills`)).json()) as { beer: string; status: string; filledWeek: string }[]
  expect(fills).toMatchObject([{ beer: 'Winter Stout', status: 'filled', filledWeek: week(0) }])
  const loans = (await (await request.get(`/api/keg-loans?kegId=${keg.id}&open=true`)).json()) as { borrower: string }[]
  expect(loans.map((l) => l.borrower)).toEqual(['Sam'])
})

test('a fill bigger than the keg is saved with a warning, and Undo takes it back out', async ({ page, request }) => {
  const keg = await createKeg(request, unique('Small keg'), 10)
  await openKegs(page)

  await kegRow(page, keg.name).getByRole('button', { name: /week \d+, empty/ }).nth(1).click()
  const dialog = page.getByRole('dialog', { name: 'New fill' })
  await dialog.getByLabel('Beer name').fill('Big batch')
  await dialog.getByLabel('Volume').fill('15')
  await dialog.getByRole('button', { name: 'Add fill' }).click()

  const toast = page.getByTestId('toast')
  await expect(toast).toContainText('is more than')
  await expect(kegRow(page, keg.name).getByRole('button', { name: /newly filled with Big batch/ })).toBeVisible()

  await toast.getByRole('button', { name: 'Undo' }).click()
  await expect(kegRow(page, keg.name).getByRole('button', { name: /newly filled/ })).toHaveCount(0)
  const fills = (await (await request.get(`/api/kegs/${keg.id}/fills`)).json()) as unknown[]
  expect(fills).toEqual([])
})

test('a second fill that starts while the first is still in the keg is saved with a warning', async ({ page, request }) => {
  const keg = await createKeg(request, unique('Busy keg'))
  await createFill(request, keg.id, 'First', week(0), { expectedEmptyWeek: week(2) })
  await openKegs(page)

  await kegRow(page, keg.name).getByRole('button', { name: /week \d+, empty/ }).last().click()
  const dialog = page.getByRole('dialog', { name: 'New fill' })
  await dialog.getByLabel('Beer name').fill('Second')
  await dialog.getByLabel('Filled on').fill(week(1))
  await dialog.getByRole('button', { name: 'Add fill' }).click()

  await expect(page.getByTestId('toast')).toContainText('already has First')
  await expect(kegRow(page, keg.name).getByRole('button', { name: /overlaps another fill/ }).first()).toBeVisible()
})

test('an overdue loan is flagged on the keg and in a note, and returning it clears the flag', async ({ page, request }) => {
  const keg = await createKeg(request, unique('Loaned keg'))
  const response = await request.post(`/api/kegs/${keg.id}/loans`, { data: { borrower: 'Alex', dateOut: week(-6), expectedReturn: week(-3), notes: null } })
  expect(response.status()).toBe(201)
  await openKegs(page)

  await expect(kegRow(page, keg.name).getByRole('button', { name: 'Overdue: Alex' })).toBeVisible()
  await expect(page.getByText(/overdue to come back/)).toBeVisible()

  await kegRow(page, keg.name).getByRole('button', { name: 'Overdue: Alex' }).click()
  const dialog = page.getByRole('dialog', { name: 'Keg loan' })
  await expect(dialog).toContainText(/Overdue by \d+ days/)
  await dialog.getByRole('button', { name: 'Mark returned' }).click()
  await dialog.getByRole('button', { name: 'Confirm return' }).click()
  await expect(kegRow(page, keg.name).getByRole('button', { name: /Overdue|On loan/ })).toHaveCount(0)
})

test('mark a fill empty from its dialog and the grid stops showing the keg as full', async ({ page, request }) => {
  const keg = await createKeg(request, unique('Emptying keg'))
  await createFill(request, keg.id, 'Pale Ale', week(0))
  await openKegs(page)

  await kegRow(page, keg.name).getByRole('button', { name: /week \d+, newly filled with Pale Ale/ }).click()
  await page.getByRole('dialog', { name: 'Edit fill' }).getByRole('button', { name: 'Mark empty' }).click()

  await expect(kegRow(page, keg.name).getByRole('button', { name: /week \d+, occupied/ })).toHaveCount(0)
  const fills = (await (await request.get(`/api/kegs/${keg.id}/fills`)).json()) as { status: string; emptiedWeek: string }[]
  expect(fills[0]).toMatchObject({ status: 'emptied', emptiedWeek: week(0) })
})

test('the range moves forward and returns to today', async ({ page, request }) => {
  await createKeg(request, unique('Any keg'))
  await openKegs(page)
  const label = page.getByTestId('range-label')
  await expect(label).not.toBeEmpty()
  const today = await label.textContent()

  await page.getByRole('button', { name: 'Next weeks' }).click()
  await expect(label).not.toHaveText(today!)
  await page.getByRole('button', { name: 'Today' }).click()
  await expect(label).toHaveText(today!)
})
