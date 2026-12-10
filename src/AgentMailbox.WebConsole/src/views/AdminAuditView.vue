<script setup lang="ts">
import { onMounted, ref } from 'vue'

import { api, type AuditEntry } from '../api'
import { errorText, formatTime } from '../format'

const entries = ref<AuditEntry[]>([])
const machine = ref('')
const agent = ref('')
const operation = ref('')
const error = ref('')
const busy = ref(false)
const more = ref(false)
const pageSize = 100

async function load(append: boolean) {
  busy.value = true
  error.value = ''
  try {
    const before = append ? entries.value.at(-1)?.id : undefined
    const page = await api.audit({ machine: machine.value.trim(), agent: agent.value.trim(), operation: operation.value.trim(), before, limit: pageSize })
    entries.value = append ? [...entries.value, ...page] : page
    more.value = page.length === pageSize
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}

onMounted(() => load(false))
</script>

<template>
  <h1>File audit</h1>
  <p class="muted">File operations routed by the hub, newest first. Each target machine keeps its own audit.log as well.</p>
  <form class="actions" @submit.prevent="load(false)">
    <input v-model="machine" placeholder="Machine" aria-label="Machine" />
    <input v-model="agent" placeholder="Agent" aria-label="Agent" />
    <input v-model="operation" placeholder="Operation, for example write" aria-label="Operation" />
    <button type="submit" :disabled="busy">Filter</button>
  </form>
  <p v-if="error" class="error">{{ error }}</p>
  <p v-else-if="entries.length === 0 && !busy" class="muted">No records.</p>
  <table v-else>
    <thead>
      <tr><th>Time</th><th>Agent</th><th>Target</th><th>Operation</th><th>Path</th><th>Result</th></tr>
    </thead>
    <tbody>
      <tr v-for="entry in entries" :key="entry.id">
        <td>{{ formatTime(entry.at) }}</td>
        <td>{{ entry.agent }}@{{ entry.source }}</td>
        <td>{{ entry.target }}</td>
        <td>{{ entry.operation }}</td>
        <td class="mono">{{ entry.root }}/{{ entry.path }}<template v-if="entry.destination"> → {{ entry.destination }}</template></td>
        <td :class="entry.result === 'ok' ? 'ok' : 'error'">{{ entry.result }}</td>
      </tr>
    </tbody>
  </table>
  <div v-if="more" class="actions">
    <button type="button" :disabled="busy" @click="load(true)">Older records</button>
  </div>
</template>
