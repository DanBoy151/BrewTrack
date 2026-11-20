import { commandHeader as header } from '../../shared/api/commands'
import { call, client } from '../../shared/api/client'
import type { components } from '../../shared/api/schema'
import type { Brew, Envelope } from '../brews/brewsApi'

export type Batch = components['schemas']['BatchDto']
export type BatchDetail = components['schemas']['BatchDetailDto']
export type Recipe = components['schemas']['RecipeDto']
export type RecipeDetail = components['schemas']['RecipeDetailDto']
export type Override = components['schemas']['OverrideDto']
export type IngredientLine = components['schemas']['IngredientLine']

export type OverrideTarget = 'bf_batch' | 'bf_recipe'

/** The fields that can be overridden, with the words the screens use for them. */
export const OVERRIDE_FIELDS: Record<OverrideTarget, { field: string; label: string; kind: 'text' | 'date' }[]> = {
  bf_batch: [
    { field: 'name', label: 'Name', kind: 'text' },
    { field: 'brewDate', label: 'Brew date', kind: 'date' },
    { field: 'styleName', label: 'Style', kind: 'text' },
  ],
  bf_recipe: [
    { field: 'name', label: 'Name', kind: 'text' },
    { field: 'styleName', label: 'Style', kind: 'text' },
  ],
}

/** The calls the Brewfather screens make. They read the cached copy, so they work while Brewfather is down. */
export const brewfatherApi = {
  batches: (query: { status?: string; q?: string; linked?: boolean; includeHidden?: boolean; limit?: number; offset?: number } = {}): Promise<Batch[]> =>
    call(() => client().GET('/api/brewfather/batches', { params: { query } })),

  batch: (id: string): Promise<BatchDetail> => call(() => client().GET('/api/brewfather/batches/{id}', { params: { path: { id } } })),

  recipes: (q?: string): Promise<Recipe[]> => call(() => client().GET('/api/brewfather/recipes', { params: { query: { q } } })),

  recipe: (id: string): Promise<RecipeDetail> => call(() => client().GET('/api/brewfather/recipes/{id}', { params: { path: { id } } })),

  overrides: (query: { drifted?: boolean; entityType?: string; entityId?: string } = {}): Promise<Override[]> =>
    call(() => client().GET('/api/overrides', { params: { query } })),

  setOverride: (entityType: OverrideTarget, entityId: string, field: string, value: string, commandId = crypto.randomUUID()) =>
    call(() => client().PUT('/api/overrides', { params: { header: header(commandId) }, body: { entityType, entityId, field, value } })) as Promise<Envelope<Override>>,

  keepOverride: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/overrides/{id}/keep', { params: { path: { id }, header: header(commandId) }, body: { version } })) as Promise<Envelope<Override>>,

  clearOverride: (id: string, version: string, commandId = crypto.randomUUID()) =>
    call(() => client().DELETE('/api/overrides/{id}', { params: { path: { id }, query: { version }, header: header(commandId) } })) as Promise<Envelope<Override>>,

  createBrewFromBatch: (id: string, commandId = crypto.randomUUID()) =>
    call(() => client().POST('/api/brewfather/batches/{id}/brew', { params: { path: { id }, header: header(commandId) } })) as Promise<Envelope<Brew>>,
}
