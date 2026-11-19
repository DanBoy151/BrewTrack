import { beforeEach, describe, expect, it } from 'vitest'
import { kegsApi } from '../features/kegs/kegsApi'
import { mockApi } from '../test/helpers'
import { mockKegApi, type KegMock } from '../test/kegMock'
import { createCommandSession } from './commandSession'

let api: KegMock
let reloads: number
let session: ReturnType<typeof createCommandSession>

beforeEach(() => {
  mockApi()
  api = mockKegApi()
  reloads = 0
  session = createCommandSession(async () => {
    reloads++
  })
})

const addKeg = (name: string) => session.run(() => kegsApi.createKeg({ name, volumeL: 19, type: 'corny' }))

describe('running a command', () => {
  it('puts a successful command on the undo stack, clears redo and reloads the data', async () => {
    const result = await addKeg('Keg 01')

    expect(result?.data.name).toBe('Keg 01')
    expect(session.undoStack.value).toEqual([result!.commandId])
    expect(session.redoStack.value).toEqual([])
    expect(reloads).toBe(1)
    expect(session.canUndo.value).toBe(true)
    expect(session.canRedo.value).toBe(false)
  })

  it('turns warnings into toasts that offer Undo for that command', async () => {
    api.warnNext = [{ code: 'FILL_EXCEEDS_KEG_VOLUME', message: '25 L is more than Keg 01 holds.' }]

    const result = await addKeg('Keg 01')

    expect(session.toasts.value).toEqual([
      expect.objectContaining({ kind: 'warn', text: '25 L is more than Keg 01 holds.', undoCommandId: result!.commandId }),
    ])
  })

  it('says why a command failed, leaves nothing on the stack and still reloads', async () => {
    api.failNext = { status: 409, code: 'KEG_NAME_TAKEN', title: 'Name already used', extra: { detail: 'There is already an active keg called Keg 01.' } }

    const result = await addKeg('Keg 01')

    expect(result).toBeNull()
    expect(session.undoStack.value).toEqual([])
    expect(session.toasts.value).toEqual([expect.objectContaining({ kind: 'error', text: 'There is already an active keg called Keg 01.' })])
    expect(reloads).toBe(1)
  })

  it('offers a reload after an edit conflict', async () => {
    api.failNext = { status: 409, code: 'CONCURRENCY_CONFLICT', title: 'This keg was changed elsewhere' }

    await addKeg('Keg 01')

    expect(session.toasts.value[0]).toMatchObject({ kind: 'error', text: 'This keg was changed elsewhere.', reload: true })
  })

  it('is busy while the command runs', async () => {
    const pending = addKeg('Keg 01')

    expect(session.busy.value).toBe(true)
    expect(session.canUndo.value).toBe(false)
    await pending
    expect(session.busy.value).toBe(false)
  })

  it('numbers toasts and dismisses them one by one', async () => {
    session.pushToast({ kind: 'info', text: 'one' })
    const second = session.pushToast({ kind: 'info', text: 'two' })

    session.dismissToast(second)

    expect(session.toasts.value.map((t) => t.text)).toEqual(['one'])
  })
})

describe('undo and redo', () => {
  it('undoes the latest command, moves it to the redo stack and reloads', async () => {
    const first = await addKeg('Keg 01')
    const second = await addKeg('Keg 02')

    expect(await session.undo()).toBe(true)

    expect(api.kegs.map((k) => k.name)).toEqual(['Keg 01'])
    expect(session.undoStack.value).toEqual([first!.commandId])
    expect(session.redoStack.value).toHaveLength(1)
    expect(session.redoStack.value[0]).not.toBe(second!.commandId)   // redo needs the id of the undo
    expect(reloads).toBe(3)
  })

  it('redoes by undoing the undo', async () => {
    await addKeg('Keg 01')
    await session.undo()

    expect(await session.redo()).toBe(true)

    expect(api.kegs.map((k) => k.name)).toEqual(['Keg 01'])
    expect(session.redoStack.value).toEqual([])
    expect(session.undoStack.value).toHaveLength(1)
  })

  it('a new command clears the redo stack', async () => {
    await addKeg('Keg 01')
    await session.undo()

    await addKeg('Keg 02')

    expect(session.redoStack.value).toEqual([])
  })

  it('takes a command off the stack when it can never be undone and says so', async () => {
    const first = await addKeg('Keg 01')
    await addKeg('Keg 02')

    const ok = await session.undo(first!.commandId)   // Keg 02 was added since, so the world has changed

    expect(ok).toBe(false)
    expect(session.undoStack.value).not.toContain(first!.commandId)
    expect(session.toasts.value.at(-1)).toMatchObject({ kind: 'error', reload: true })
    expect(session.toasts.value.at(-1)!.text).toContain('cannot be undone')
  })

  it('does nothing when there is nothing to undo or redo', async () => {
    expect(await session.undo()).toBe(false)
    expect(await session.redo()).toBe(false)
    expect(reloads).toBe(0)
    expect(session.toasts.value).toEqual([])
  })
})
