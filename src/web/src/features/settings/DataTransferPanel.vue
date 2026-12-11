<script setup lang="ts">
import { computed, ref } from 'vue'
import { useStatusStore } from '../../app/statusStore'
import { api, type ImportPreview } from '../../shared/api/client'
import { ApiError, NetworkError } from '../../shared/api/errors'
import { useSettingsStore } from './settingsStore'

const settings = useSettingsStore()
const status = useStatusStore()

type Stage = 'idle' | 'working' | 'confirm' | 'done'

const stage = ref<Stage>('idle')
const message = ref('')
const problems = ref<string[]>([])
const preview = ref<ImportPreview | null>(null)
const backupFile = ref('')

const tableRows = computed(() => {
  if (!preview.value) return []
  const current = preview.value.current as Record<string, number>
  const incoming = preview.value.willReplace as Record<string, number>
  return Object.keys(incoming).map((name) => ({ name, current: current[name] ?? 0, incoming: incoming[name] }))
})

function describe(error: unknown): { message: string; problems: string[] } {
  if (error instanceof ApiError) {
    return { message: error.detail ?? error.title, problems: Object.values(error.errors).flat() }
  }
  if (error instanceof NetworkError) return { message: 'Cannot reach BrewTrack.', problems: [] }
  throw error
}

function fail(error: unknown) {
  const found = describe(error)
  message.value = found.message
  problems.value = found.problems
  stage.value = 'idle'
}

function reset() {
  stage.value = 'idle'
  message.value = ''
  problems.value = []
  preview.value = null
}

async function download() {
  message.value = ''
  try {
    const text = await api.exportText()
    const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }))
    const link = document.createElement('a')
    link.href = url
    link.download = `brewtrack-${new Date().toISOString().slice(0, 10)}.json`
    link.click()
    URL.revokeObjectURL(url)
  } catch (error) {
    fail(error)
  }
}

async function chooseFile(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return
  reset()
  stage.value = 'working'

  let document: unknown
  try {
    document = JSON.parse(await file.text())
  } catch {
    message.value = 'That file is not valid JSON.'
    stage.value = 'idle'
    return
  }
  try {
    preview.value = await api.previewImport(document)
    stage.value = 'confirm'
  } catch (error) {
    fail(error)
  }
}

async function confirmImport() {
  if (!preview.value) return
  stage.value = 'working'
  try {
    const result = await api.runImport(preview.value.previewToken)
    backupFile.value = result.backupFile
    preview.value = null
    // Everything has been replaced, so reload what the app is showing.
    await Promise.all([settings.load(), status.refresh()])
    stage.value = 'done'
  } catch (error) {
    fail(error)
  }
}
</script>

<template>
  <section class="card transfer" aria-labelledby="transfer-title">
    <h2 id="transfer-title">Export and import</h2>
    <p class="muted">
      The export is a single JSON file of your data. Importing it replaces everything currently stored. BrewTrack saves
      a backup of the current data first.
    </p>

    <div class="actions">
      <button type="button" @click="download">Export data</button>
      <label class="file-button">
        Import data…
        <input type="file" accept="application/json,.json" aria-label="Import file" @change="chooseFile" />
      </label>
    </div>

    <p v-if="stage === 'working'" role="status">Working…</p>

    <div v-if="message" role="alert" class="problem">
      <p class="field-error">{{ message }}</p>
      <ul v-if="problems.length">
        <li v-for="p in problems" :key="p">{{ p }}</li>
      </ul>
    </div>

    <div v-if="stage === 'confirm' && preview" class="confirm" role="group" aria-label="Confirm import">
      <h3>Replace all current data?</h3>
      <table>
        <thead>
          <tr><th>Table</th><th>Now</th><th>After import</th></tr>
        </thead>
        <tbody>
          <tr v-for="row in tableRows" :key="row.name">
            <td>{{ row.name }}</td><td>{{ row.current }}</td><td>{{ row.incoming }}</td>
          </tr>
        </tbody>
      </table>
      <p v-if="preview.upgradedFrom" class="muted">
        This file is from an older version (format {{ preview.upgradedFrom }}) and will be upgraded.
      </p>
      <div class="actions">
        <button type="button" class="danger" @click="confirmImport">Replace everything</button>
        <button type="button" @click="reset">Cancel</button>
      </div>
    </div>

    <p v-if="stage === 'done'" role="status" class="done">
      Import complete. The previous data was saved to <code>{{ backupFile }}</code>.
    </p>
  </section>
</template>

<style scoped>
.transfer {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 0.75rem;
  align-content: start;
  min-width: 0;
  overflow-x: auto;
}
.transfer h2,
.transfer p {
  margin: 0;
}
.transfer h2 {
  font-size: 1.05rem;
}
.actions {
  display: flex;
  gap: 0.75rem;
  flex-wrap: wrap;
}
.file-button {
  position: relative;
  display: inline-block;
  padding: 0.45rem 0.9rem;
  border: 1px solid var(--line-strong);
  border-radius: 0.5rem;
  background: var(--surface);
  cursor: pointer;
}
.file-button input {
  position: absolute;
  inset: 0;
  opacity: 0;
  cursor: pointer;
}
.confirm table {
  border-collapse: collapse;
  width: 100%;
  margin-bottom: 0.75rem;
}
.confirm th,
.confirm td {
  text-align: left;
  padding: 0.3rem 0.5rem;
  border-bottom: 1px solid var(--line);
}
.done {
  color: var(--accent);
  margin: 0;
}
</style>
