import { computed, ref } from 'vue'
import { ApiError, NetworkError } from './api/errors'
import type { ApiWarning, Envelope } from '../features/brews/brewsApi'
import { undoCommand } from './api/commands'

export interface Toast {
  id: number
  kind: 'info' | 'warn' | 'error'
  text: string
  /** When set, the toast offers an Undo for this command. */
  undoCommandId?: string
  /** A "Reload" button, for an edit conflict. */
  reload?: boolean
}

export function describeError(error: unknown): string {
  if (error instanceof ApiError) return error.detail ?? error.title
  if (error instanceof NetworkError) return 'Cannot reach BrewTrack.'
  return 'Something went wrong.'
}

/**
 * The part of a screen's state that is about commands rather than data: the toasts, the undo and redo stacks, and one
 * place that runs a command (UI Design, section 5). A screen's store creates one with the function that reloads its data.
 * After a command the data is reloaded, so the server stays the only place that works out what the screen shows.
 */
export function createCommandSession(reload: () => Promise<void>) {
  const toasts = ref<Toast[]>([])
  const undoStack = ref<string[]>([])
  const redoStack = ref<string[]>([])
  const busy = ref(false)
  let nextToast = 1

  const canUndo = computed(() => undoStack.value.length > 0 && !busy.value)
  const canRedo = computed(() => redoStack.value.length > 0 && !busy.value)

  function pushToast(toast: Omit<Toast, 'id'>): number {
    const id = nextToast++
    toasts.value = [...toasts.value, { ...toast, id }]
    return id
  }

  function dismissToast(id: number): void {
    toasts.value = toasts.value.filter((t) => t.id !== id)
  }

  function warn(warnings: ApiWarning[], commandId: string): void {
    for (const w of warnings) pushToast({ kind: 'warn', text: w.message, undoCommandId: commandId })
  }

  /**
   * Runs one command. On success it goes on the undo stack (clearing redo), its warnings become toasts with an Undo, and
   * the data is reloaded. On failure the toast says why and the data is reloaded, so the screen shows what the server holds.
   */
  async function run<T>(action: () => Promise<Envelope<T>>): Promise<Envelope<T> | null> {
    busy.value = true
    try {
      const envelope = await action()
      undoStack.value = [...undoStack.value, envelope.commandId]
      redoStack.value = []
      warn(envelope.warnings, envelope.commandId)
      await reload()
      return envelope
    } catch (error) {
      if (error instanceof ApiError && error.code === 'CONCURRENCY_CONFLICT') {
        pushToast({ kind: 'error', text: `${error.title}.`, reload: true })
      } else {
        pushToast({ kind: 'error', text: describeError(error) })
      }
      await reload()
      return null
    } finally {
      busy.value = false
    }
  }

  async function reverse(target: string, onSuccess: (newCommandId: string) => void, conflictText: string, onConflict: () => void) {
    busy.value = true
    try {
      const envelope = await undoCommand(target)
      onSuccess(envelope.commandId)
      warn(envelope.warnings, envelope.commandId)
      await reload()
      return true
    } catch (error) {
      if (error instanceof ApiError && error.code === 'UNDO_CONFLICT') {
        onConflict()   // it can never be reversed now, so it leaves the stack and the user is not stuck on it
        pushToast({ kind: 'error', text: conflictText, reload: true })
      } else {
        pushToast({ kind: 'error', text: describeError(error) })
      }
      return false
    } finally {
      busy.value = false
    }
  }

  /** Undoes the most recent command of this session, or the one a toast names. */
  async function undo(commandId?: string): Promise<boolean> {
    const target = commandId ?? undoStack.value[undoStack.value.length - 1]
    if (!target) return false
    return reverse(
      target,
      (id) => {
        undoStack.value = undoStack.value.filter((x) => x !== target)
        redoStack.value = [...redoStack.value, id]
      },
      'That was changed elsewhere, so it cannot be undone. Reload to see the latest.',
      () => { undoStack.value = undoStack.value.filter((x) => x !== target) },
    )
  }

  /** Redo is an undo of the undo (API Outline, section 2.5). */
  async function redo(): Promise<boolean> {
    const target = redoStack.value[redoStack.value.length - 1]
    if (!target) return false
    return reverse(
      target,
      (id) => {
        redoStack.value = redoStack.value.slice(0, -1)
        undoStack.value = [...undoStack.value, id]
      },
      'That was changed elsewhere, so it cannot be redone. Reload to see the latest.',
      () => { redoStack.value = redoStack.value.slice(0, -1) },
    )
  }

  return { toasts, undoStack, redoStack, busy, canUndo, canRedo, pushToast, dismissToast, run, undo, redo }
}

export type CommandSession = ReturnType<typeof createCommandSession>
