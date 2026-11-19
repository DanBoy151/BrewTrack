import createClient from 'openapi-fetch'
import type { components, paths } from './schema'
import { NetworkError, toApiError } from './errors'

export type StatusResponse = components['schemas']['StatusResponse']
export type ImportPreview = components['schemas']['ImportPreview']
export type ImportResult = components['schemas']['ImportResult']
export type ProviderStatus = components['schemas']['ProviderStatus']
export type RefreshResult = components['schemas']['RefreshResult']

/** Settings as the API returns them: setting key to JSON value. */
export type SettingsMap = Record<string, unknown>

// The generated types describe a free-form JSON value as `never`, so request and response bodies that hold
// settings are cast in the wrappers below. Everything else is typed by the generated schema.

export function client() {
  // Same origin in production (the web container proxies /api). An absolute base also keeps the tests simple.
  return createClient<paths>({ baseUrl: globalThis.location?.origin ?? '' })
}

/** Runs a request. Turns a transport failure into NetworkError and an error response into ApiError. */
export async function call<T>(run: () => Promise<{ data?: T; error?: unknown; response: Response }>): Promise<T> {
  let result
  try {
    result = await run()
  } catch (cause) {
    throw new NetworkError(cause)
  }
  if (result.error !== undefined || !result.response.ok) {
    throw toApiError(result.response.status, result.error)
  }
  return result.data as T
}

export const api = {
  status: () => call(() => client().GET('/api/status')),

  /** Starts a sync and answers at once. The status endpoint says when it has finished. */
  refreshProvider: (provider: string): Promise<RefreshResult> =>
    call(() => client().POST('/api/integrations/{provider}/refresh', { params: { path: { provider }, query: {} } })),

  async settings(): Promise<SettingsMap> {
    return (await call(() => client().GET('/api/settings'))) as unknown as SettingsMap
  },

  /** Changes settings in one command. The command id makes a retry after a dropped connection harmless. */
  async patchSettings(changes: SettingsMap, commandId: string = crypto.randomUUID()): Promise<SettingsMap> {
    const envelope = await call(() =>
      client().PATCH('/api/settings', {
        body: changes as never,
        params: { header: { 'X-Command-Id': commandId } },
      }),
    )
    return envelope.data as unknown as SettingsMap
  },

  /** Downloads the export as text, so the page can save it as a file. */
  async exportText(): Promise<string> {
    let response: Response
    try {
      response = await fetch(`${globalThis.location?.origin ?? ''}/api/export`)
    } catch (cause) {
      throw new NetworkError(cause)
    }
    if (!response.ok) throw toApiError(response.status, await response.json().catch(() => undefined))
    return response.text()
  },

  previewImport: (document: unknown) =>
    call(() => client().POST('/api/import/preview', { body: document as never })),

  runImport: (previewToken: string) =>
    call(() => client().POST('/api/import', { body: { previewToken, confirmReplace: true } })),
}
