<script setup lang="ts">
import { onMounted, ref } from 'vue'

import { api, type MachineDetails } from '../api'
import { errorText, formatTime } from '../format'

const props = defineProps<{ id: string }>()

const details = ref<MachineDetails | null>(null)
const viewers = ref('')
const error = ref('')
const notice = ref('')
const busy = ref(false)

async function load() {
  try {
    details.value = await api.machineDetails(props.id)
    viewers.value = details.value.viewers.join(', ')
  } catch (e) {
    error.value = errorText(e)
  }
}

async function save() {
  busy.value = true
  error.value = ''
  notice.value = ''
  try {
    const list = viewers.value.split(/[\s,]+/).filter((v) => v !== '')
    const saved = await api.setViewers(props.id, list)
    viewers.value = saved.join(', ')
    notice.value = saved.length === 0 ? 'No other machine may see this machine.' : `Saved. ${saved.join(', ')} may see this machine.`
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}

const list = (machines: string[]) => (machines.length === 0 ? '-' : machines.join(', '))

onMounted(load)
</script>

<template>
  <h1>Machine {{ id }}</h1>
  <p v-if="error" class="error">{{ error }}</p>
  <template v-if="details">
    <div class="card">
      <dl>
        <dt>State</dt><dd :class="details.online ? 'ok' : 'muted'">{{ details.online ? 'online' : 'offline' }}</dd>
        <dt>Reported</dt><dd>{{ details.reported_at ? formatTime(details.reported_at) : 'never' }}</dd>
        <template v-if="details.daemon_version"><dt>Daemon</dt><dd>{{ details.daemon_version }} ({{ details.os }})</dd></template>
      </dl>
    </div>

    <h2>Agents</h2>
    <p class="muted">Each agent writes its own profile with <code>mailbox agent set</code>. The profile is shown only and never affects review or file access.</p>
    <p v-if="details.agents.length === 0" class="muted">No agent has a profile or a wake command.</p>
    <table v-else>
      <thead>
        <tr><th>Agent</th><th>Harness</th><th>Model</th><th>Description</th><th>Wake</th><th>Last active</th></tr>
      </thead>
      <tbody>
        <tr v-for="agent in details.agents" :key="agent.name">
          <td>{{ agent.name }}@{{ details.id }}</td>
          <td>{{ agent.harness ?? '-' }} {{ agent.harness_version ?? '' }}</td>
          <td>{{ agent.model ?? '-' }}</td>
          <td>{{ agent.description ?? '' }}</td>
          <td>{{ agent.wake ? 'registered' : '-' }}</td>
          <td>{{ agent.last_active ? formatTime(agent.last_active) : '-' }}</td>
        </tr>
      </tbody>
    </table>

    <h2>Roots</h2>
    <p class="muted">As configured on {{ details.id }}. The local paths are not reported.</p>
    <p v-if="details.roots.length === 0" class="muted">No roots.</p>
    <table v-else>
      <thead>
        <tr><th>Root</th><th>Read</th><th>Write</th><th>Delete</th></tr>
      </thead>
      <tbody>
        <tr v-for="root in details.roots" :key="root.name">
          <td class="mono">{{ details.id }}:{{ root.name }}</td>
          <td>{{ list(root.read) }}</td>
          <td>{{ list(root.write) }}</td>
          <td>{{ root.allow_remove ? 'allowed' : '-' }}</td>
        </tr>
      </tbody>
    </table>

    <h2>Visibility</h2>
    <p class="muted">
      Machines with a common owner always see each other. The machines listed here may also see the agents and roots of
      {{ details.id }} in <code>mailbox agents</code>. The grant is one-way and does not restrict messages or file requests.
    </p>
    <form v-if="details.owner" class="card" @submit.prevent="save">
      <label>Machines that may see {{ details.id }}, separated by commas <input v-model="viewers" class="mono" placeholder="ws1, lab3" /></label>
      <p v-if="notice" class="notice">{{ notice }}</p>
      <div class="actions"><button type="submit" class="primary" :disabled="busy">Save</button></div>
    </form>
    <p v-else>{{ list(details.viewers) }} <span class="muted">Only the owners of {{ details.id }} change this list.</span></p>
  </template>
</template>
