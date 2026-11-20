<script setup lang="ts">
import { computed } from 'vue'
import { isOk, type Dashboard } from './dashboardApi'
import { emptySoonText, loanText } from './dashboardFormat'
import WidgetCard from './WidgetCard.vue'

/** Kegs that should run out soon, and kegs that are out on loan (overdue first). Read from the keg module. */
const props = defineProps<{ dashboard: Dashboard }>()

const section = computed(() => props.dashboard.kegs)
const loans = computed(() => (isOk(section.value) ? [...section.value.data.loans].sort((a, b) => Number(b.overdue) - Number(a.overdue) || a.expectedReturn.localeCompare(b.expectedReturn)) : []))
</script>

<template>
  <WidgetCard title="Kegs" to="/kegs" link-label="Open the keg grid" :available="isOk(section)" :error="section.error">
    <template v-if="isOk(section)">
      <h3>Empty soon</h3>
      <p v-if="section.data.emptySoon.length === 0" class="muted">No kegs are due to run out in the next {{ section.data.emptySoonWeeks }} weeks.</p>
      <ul v-else class="rows" aria-label="Kegs empty soon">
        <li v-for="e in section.data.emptySoon" :key="e.fill.id" :class="{ late: e.late }">
          <strong>{{ e.kegName }}</strong>
          <span>{{ e.fill.beer }}</span>
          <span v-if="e.onTap" class="tag">on {{ e.onTap.tapName }}</span>
          <span class="muted">{{ emptySoonText(e) }}</span>
        </li>
      </ul>

      <h3>Loaned out</h3>
      <p v-if="loans.length === 0" class="muted">No kegs are out on loan.</p>
      <ul v-else class="rows" aria-label="Kegs on loan">
        <li v-for="l in loans" :key="l.id" :class="{ late: l.overdue }">
          <strong>{{ l.kegName }}</strong>
          <span>{{ l.borrower }}</span>
          <span :class="l.overdue ? 'overdue' : 'muted'">{{ loanText(l) }}</span>
        </li>
      </ul>
    </template>
  </WidgetCard>
</template>

<style scoped>
h3 {
  margin: 0.5rem 0 0.25rem;
  font-size: 0.9rem;
  color: var(--muted);
  font-weight: 600;
}
.rows {
  list-style: none;
  margin: 0;
  padding: 0;
}
.rows li {
  display: flex;
  flex-wrap: wrap;
  gap: 0.2rem 0.6rem;
  padding: 0.25rem 0;
}
.overdue {
  color: var(--warn);
  font-weight: 600;
}
.tag {
  color: var(--accent);
}
</style>
