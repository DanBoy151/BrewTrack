<script setup lang="ts">
import { computed } from 'vue'
import BaseDialog from '../../shared/ui/BaseDialog.vue'
import UnitDisplay from '../../shared/ui/UnitDisplay.vue'
import type { GridRow, Keg } from './kegsApi'

/** "Which keg?", asked when a fill is started from somewhere that has not already picked one. Empty kegs come first. */
const props = defineProps<{ rows: GridRow[] }>()
const emit = defineEmits<{ choose: [keg: Keg]; close: [] }>()

const free = (row: GridRow) => !row.current && !row.loan
const choices = computed(() => props.rows.filter((r) => !r.keg.retiredAt).sort((a, b) => Number(free(b)) - Number(free(a))))

function state(row: GridRow): string {
  if (row.loan) return `On loan to ${row.loan.borrower}`
  return row.current ? `Has ${row.current.beer}` : 'Empty'
}
</script>

<template>
  <BaseDialog label="Which keg are you filling?" width="26rem" @close="emit('close')">
    <p v-if="choices.length === 0" class="muted">There are no kegs in use. Add one from "Kegs…".</p>
    <ul v-else>
      <li v-for="row in choices" :key="row.keg.id">
        <button type="button" @click="emit('choose', row.keg)">
          <strong>{{ row.keg.name }}</strong>
          <span class="muted"><UnitDisplay kind="volume" :value="row.keg.volumeL" /> · {{ state(row) }}</span>
        </button>
      </li>
    </ul>
  </BaseDialog>
</template>

<style scoped>
ul {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 0.4rem;
}
button {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  gap: 0.2rem 0.75rem;
  width: 100%;
  min-height: 2.75rem;
  text-align: left;
}
p {
  margin: 0;
}
</style>
