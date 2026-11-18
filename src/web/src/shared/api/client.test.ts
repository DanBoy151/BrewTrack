import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'
import { problem } from '../../test/helpers'
import { server } from '../../test/setup'
import { api } from './client'
import { ApiError, NetworkError, toApiError } from './errors'

describe('toApiError', () => {
  it('keeps the code, title, detail and field errors of a problem document', () => {
    const error = toApiError(400, {
      code: 'VALIDATION_FAILED',
      title: 'Validation failed',
      detail: 'One or more fields are invalid.',
      errors: { 'ui.theme': ['Must be one of: system, light, dark.'] },
    })

    expect(error).toBeInstanceOf(ApiError)
    expect(error.status).toBe(400)
    expect(error.code).toBe('VALIDATION_FAILED')
    expect(error.message).toBe('One or more fields are invalid.')
    expect(error.errors['ui.theme']).toEqual(['Must be one of: system, light, dark.'])
  })

  it('keeps the correlation id of an unexpected error', () => {
    expect(toApiError(500, { code: 'INTERNAL_ERROR', title: 'Unexpected error', correlationId: 'abc' }).correlationId).toBe('abc')
  })

  it('still produces a usable error when the body is not a problem document', () => {
    const error = toApiError(502, '<html>Bad gateway</html>')

    expect(error.code).toBe('HTTP_502')
    expect(error.title).toBe('Request failed')
    expect(error.errors).toEqual({})
  })

  it('ignores field errors that are not lists of messages', () => {
    expect(toApiError(400, { errors: { a: 'nope', b: ['yes'] } }).errors).toEqual({ b: ['yes'] })
  })
})

describe('api client', () => {
  it('returns the data of a successful call', async () => {
    server.use(http.get('*/api/status', () => HttpResponse.json({ appVersion: '0.1.0', serverTime: 'x', providers: [] })))

    expect((await api.status()).appVersion).toBe('0.1.0')
  })

  it('turns an error response into an ApiError carrying the stable code', async () => {
    server.use(http.patch('*/api/settings', () => problem(409, 'COMMAND_ALREADY_APPLIED', 'Command already applied')))

    const error = await api.patchSettings({ 'ui.theme': 'dark' }).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).code).toBe('COMMAND_ALREADY_APPLIED')
    expect((error as ApiError).status).toBe(409)
  })

  it('turns a failure to connect into a NetworkError, not an ApiError', async () => {
    server.use(http.get('*/api/status', () => HttpResponse.error()))

    await expect(api.status()).rejects.toBeInstanceOf(NetworkError)
  })

  it('sends a command id with every settings change so a retry is harmless', async () => {
    let seen: string | null = null
    server.use(
      http.patch('*/api/settings', ({ request }) => {
        seen = request.headers.get('x-command-id')
        return HttpResponse.json({ commandId: 'c', data: { 'ui.theme': 'dark' }, warnings: [] })
      }),
    )

    await api.patchSettings({ 'ui.theme': 'dark' })

    expect(seen).toMatch(/^[0-9a-f-]{36}$/)
  })

  it('uses the command id it is given', async () => {
    let seen: string | null = null
    server.use(
      http.patch('*/api/settings', ({ request }) => {
        seen = request.headers.get('x-command-id')
        return HttpResponse.json({ commandId: 'c', data: {}, warnings: [] })
      }),
    )

    await api.patchSettings({ 'ui.theme': 'dark' }, '11111111-1111-1111-1111-111111111111')

    expect(seen).toBe('11111111-1111-1111-1111-111111111111')
  })

  it('reads the export as text', async () => {
    server.use(http.get('*/api/export', () => HttpResponse.text('{"format_version":1}')))

    expect(await api.exportText()).toBe('{"format_version":1}')
  })

  it('reports a failed export as an ApiError', async () => {
    server.use(http.get('*/api/export', () => problem(500, 'INTERNAL_ERROR', 'Unexpected error')))

    await expect(api.exportText()).rejects.toMatchObject({ code: 'INTERNAL_ERROR' })
  })
})
