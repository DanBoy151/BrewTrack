<script setup lang="ts">
import { useStatusStore } from '../../app/statusStore'

const status = useStatusStore()
</script>

<template>
  <section class="page">
    <h1>BrewTrack</h1>
    <p class="muted">The foundation is in place. The brew calendar, kegs, taps and the rest arrive stage by stage.</p>
    <div class="card" data-testid="server-card">
      <h2>Server</h2>
      <p v-if="status.status">Version {{ status.status.appVersion }}</p>
      <p v-else class="muted">Checking the server…</p>
    </div>
  </section>
</template>
