import { screen } from '@testing-library/vue'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mockApi, problem, renderWithApp } from '../../test/helpers'
import { server } from '../../test/setup'
import DataTransferPanel from './DataTransferPanel.vue'

const preview = {
  previewToken: 'token-1',
  formatVersion: 1,
  upgradedFrom: null,
  willReplace: { settings: 10, audit_log: 4 },
  current: { settings: 10, audit_log: 2 },
  expiresAt: '2026-11-18T09:15:00Z',
}

function exportFile(content: string, name = 'brewtrack.json') {
  return new File([content], name, { type: 'application/json' })
}

async function choose(file: File) {
  await userEvent.upload(screen.getByLabelText('Import file'), file)
}

describe('DataTransferPanel', () => {
  beforeEach(() => mockApi())
  afterEach(() => vi.restoreAllMocks())

  it('downloads the export as a file', async () => {
    server.use(http.get('*/api/export', () => HttpResponse.text('{"format_version":1}')))
    const createUrl = vi.fn(() => 'blob:fake')
    const revokeUrl = vi.fn()
    Object.assign(URL, { createObjectURL: createUrl, revokeObjectURL: revokeUrl })
    const clicked: string[] = []
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      clicked.push(this.download)
    })
    await renderWithApp(DataTransferPanel)

    await userEvent.click(screen.getByRole('button', { name: 'Export data' }))

    await vi.waitFor(() => expect(clicked).toHaveLength(1))
    expect(clicked[0]).toMatch(/^brewtrack-\d{4}-\d{2}-\d{2}\.json$/)
    expect(createUrl).toHaveBeenCalledOnce()
    expect(revokeUrl).toHaveBeenCalledWith('blob:fake')
  })

  it('reports a failed export', async () => {
    server.use(http.get('*/api/export', () => problem(500, 'INTERNAL_ERROR', 'Unexpected error')))
    await renderWithApp(DataTransferPanel)

    await userEvent.click(screen.getByRole('button', { name: 'Export data' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Unexpected error')
  })

  it('shows what will be replaced and waits for confirmation before importing', async () => {
    let imported = false
    server.use(
      http.post('*/api/import/preview', () => HttpResponse.json(preview)),
      http.post('*/api/import', () => {
        imported = true
        return HttpResponse.json({ backupFile: 'x.json', replaced: {} })
      }),
    )
    await renderWithApp(DataTransferPanel)

    await choose(exportFile('{"format_version":1}'))

    const dialog = await screen.findByRole('group', { name: 'Confirm import' })
    expect(dialog).toHaveTextContent('Replace all current data?')
    expect(dialog).toHaveTextContent('audit_log')
    expect(dialog).toHaveTextContent('2')   // now
    expect(dialog).toHaveTextContent('4')   // after
    expect(imported).toBe(false)
  })

  it('sends the preview token with the confirmation, then reports the backup file and reloads the data', async () => {
    let body: unknown
    let reloaded = 0
    server.use(
      http.post('*/api/import/preview', () => HttpResponse.json(preview)),
      http.post('*/api/import', async ({ request }) => {
        body = await request.json()
        return HttpResponse.json({ backupFile: 'brewtrack-pre-import-20261118T090000Z.json', replaced: {} })
      }),
      http.get('*/api/settings', () => {
        reloaded++
        return HttpResponse.json({})
      }),
    )
    await renderWithApp(DataTransferPanel)
    await choose(exportFile('{"format_version":1}'))

    await userEvent.click(await screen.findByRole('button', { name: 'Replace everything' }))

    expect(await screen.findByText(/Import complete/)).toHaveTextContent('brewtrack-pre-import-20261118T090000Z.json')
    expect(body).toEqual({ previewToken: 'token-1', confirmReplace: true })
    expect(reloaded).toBe(1)
  })

  it('does not import when cancelled', async () => {
    let imported = false
    server.use(
      http.post('*/api/import/preview', () => HttpResponse.json(preview)),
      http.post('*/api/import', () => {
        imported = true
        return HttpResponse.json({})
      }),
    )
    await renderWithApp(DataTransferPanel)
    await choose(exportFile('{}'))

    await userEvent.click(await screen.findByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('group', { name: 'Confirm import' })).not.toBeInTheDocument()
    expect(imported).toBe(false)
  })

  it('mentions an upgrade when the file is from an older format', async () => {
    server.use(http.post('*/api/import/preview', () => HttpResponse.json({ ...preview, upgradedFrom: 1 })))
    await renderWithApp(DataTransferPanel)

    await choose(exportFile('{}'))

    expect(await screen.findByText(/older version \(format 1\)/)).toBeInTheDocument()
  })

  it('rejects a file that is not JSON without calling the server', async () => {
    await renderWithApp(DataTransferPanel)

    await choose(exportFile('this is not json'))

    expect(await screen.findByRole('alert')).toHaveTextContent('That file is not valid JSON.')
  })

  it('lists the problems the server found in the file', async () => {
    server.use(
      http.post('*/api/import/preview', () =>
        problem(400, 'IMPORT_INVALID', 'Cannot import this file', {
          detail: 'The file has problems. Nothing was changed.',
          errors: { 'settings.ui.theme': ['Must be one of: system, light, dark.'] },
        }),
      ),
    )
    await renderWithApp(DataTransferPanel)

    await choose(exportFile('{}'))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('The file has problems. Nothing was changed.')
    expect(alert).toHaveTextContent('Must be one of: system, light, dark.')
    expect(screen.queryByRole('group', { name: 'Confirm import' })).not.toBeInTheDocument()
  })

  it('reports a file from a newer version', async () => {
    server.use(
      http.post('*/api/import/preview', () =>
        problem(400, 'IMPORT_FORMAT_UNSUPPORTED', 'Export is from a newer version', {
          detail: 'This file is format version 2. This app understands up to 1.',
        }),
      ),
    )
    await renderWithApp(DataTransferPanel)

    await choose(exportFile('{}'))

    expect(await screen.findByRole('alert')).toHaveTextContent('format version 2')
  })

  it('reports an expired preview and returns to the start', async () => {
    server.use(
      http.post('*/api/import/preview', () => HttpResponse.json(preview)),
      http.post('*/api/import', () =>
        problem(409, 'IMPORT_TOKEN_EXPIRED', 'Preview expired', { detail: 'Preview the file again before importing.' }),
      ),
    )
    await renderWithApp(DataTransferPanel)
    await choose(exportFile('{}'))

    await userEvent.click(await screen.findByRole('button', { name: 'Replace everything' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Preview the file again before importing.')
    expect(screen.queryByRole('button', { name: 'Replace everything' })).not.toBeInTheDocument()
  })

  it('says so when the server cannot be reached', async () => {
    server.use(http.post('*/api/import/preview', () => HttpResponse.error()))
    await renderWithApp(DataTransferPanel)

    await choose(exportFile('{}'))

    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach BrewTrack.')
  })
})
