<script setup lang="ts">
import { RouterLink } from 'vue-router'
import { useStatusStore } from '../../app/statusStore'

const status = useStatusStore()
</script>

<template>
  <section class="page">
    <h1>BrewTrack</h1>
    <p class="muted">The brew calendar, the kegs, the taps and the Brewfather batches are ready. The rest arrives stage by stage.</p>
    <p><RouterLink to="/brews">Open the brew calendar</RouterLink></p>
    <p><RouterLink to="/kegs">Open the keg grid</RouterLink></p>
    <p><RouterLink to="/taps">Open the tap board</RouterLink></p>
    <p><RouterLink to="/batches">Open the Brewfather batches</RouterLink></p>
    <div class="card" data-testid="server-card">
      <h2>Server</h2>
      <p v-if="status.status">Version {{ status.status.appVersion }}</p>
      <p v-else class="muted">Checking the server…</p>
    </div>
  </section>
</template>
