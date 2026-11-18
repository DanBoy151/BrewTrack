<script setup lang="ts">
import { useStatusStore } from './statusStore'

const status = useStatusStore()
</script>

<template>
  <section class="unreachable" role="alert">
    <h1>Cannot reach BrewTrack</h1>
    <p>The server did not answer. Check that it is running and that you are on the home network.</p>
    <button type="button" class="primary" @click="status.refresh()">Try again</button>
  </section>
</template>

<style scoped>
.unreachable {
  max-width: 30rem;
  margin: 4rem auto;
  padding: 0 1rem;
  text-align: center;
}
</style>
