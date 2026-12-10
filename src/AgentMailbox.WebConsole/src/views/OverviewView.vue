<script setup lang="ts">
import { onMounted, ref } from 'vue'

import { api, type MachineInfo } from '../api'
import { errorText } from '../format'

const machines = ref<MachineInfo[]>([])
const error = ref('')

onMounted(async () => {
  try {
    machines.value = await api.machines()
  } catch (e) {
    error.value = errorText(e)
  }
})
</script>

<template>
  <h1>Machines</h1>
  <p v-if="error" class="error">{{ error }}</p>
  <p v-else-if="machines.length === 0" class="muted">This user owns no machines.</p>
  <table v-else>
    <thead>
      <tr><th>Machine</th><th>State</th><th>Pending reviews</th><th /></tr>
    </thead>
    <tbody>
      <tr v-for="machine in machines" :key="machine.id">
        <td><RouterLink :to="{ name: 'machine', params: { id: machine.id } }">{{ machine.id }}</RouterLink></td>
        <td :class="machine.online ? 'ok' : 'muted'">{{ machine.online ? 'online' : 'offline' }}</td>
        <td><RouterLink v-if="machine.pending_reviews > 0" to="/review">{{ machine.pending_reviews }}</RouterLink><span v-else>0</span></td>
        <td><RouterLink :to="{ name: 'policy', params: { machine: machine.id } }">Policy</RouterLink></td>
      </tr>
    </tbody>
  </table>
</template>
