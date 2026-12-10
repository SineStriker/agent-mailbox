<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'

import { api, type AdminMachineEntry, type MachineCredential, type UserEntry } from '../api'
import { errorText, formatTime } from '../format'
import AdminPassword from './AdminPassword.vue'

const machines = ref<AdminMachineEntry[]>([])
const users = ref<UserEntry[]>([])
const password = ref('')
const error = ref('')
const notice = ref('')
const busy = ref(false)
const newId = ref('')
const newKey = ref('')
const credential = ref<{ machine: string; value: MachineCredential } | null>(null)
const ownerChoice = ref<Record<string, string>>({})

const userNames = computed(() => users.value.map((user) => user.name))

async function load() {
  try {
    ;[machines.value, users.value] = await Promise.all([api.allMachines(), api.users()])
  } catch (e) {
    error.value = errorText(e)
  }
}

async function run(action: () => Promise<void>, done: string) {
  busy.value = true
  error.value = ''
  notice.value = ''
  try {
    await action()
    notice.value = done
    await load()
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}

function add() {
  const id = newId.value.trim()
  return run(async () => {
    credential.value = { machine: id, value: await api.addMachine(id, password.value, newKey.value.trim() || undefined) }
    newId.value = ''
    newKey.value = ''
  }, `Machine ${id} registered.`)
}

function replaceToken(id: string) {
  if (window.confirm(`Issue a new token for ${id}? The current token stops working and ${id} is disconnected.`)) {
    return run(async () => {
      credential.value = { machine: id, value: await api.replaceToken(id, password.value) }
    }, `New token issued for ${id}.`)
  }
}

function remove(id: string) {
  if (window.confirm(`Remove machine ${id}? Its token stops working and it is disconnected.`)) {
    return run(() => api.removeMachine(id, password.value), `Machine ${id} removed.`)
  }
}

function addOwner(id: string) {
  const user = ownerChoice.value[id]
  if (user) {
    return run(() => api.addOwner(id, user, password.value), `${user} now owns ${id}.`)
  }
}

function removeOwner(id: string, user: string) {
  return run(() => api.removeOwner(id, user, password.value), `${user} no longer owns ${id}.`)
}

onMounted(load)
</script>

<template>
  <h1>Machines</h1>
  <AdminPassword v-model="password" />
  <p v-if="error" class="error">{{ error }}</p>
  <p v-if="notice" class="notice">{{ notice }}</p>
  <div v-if="credential" class="card">
    <template v-if="credential.value.token">
      <h2>Token of {{ credential.machine }}</h2>
      <p>Store this token in the token file of the daemon of {{ credential.machine }}. The hub keeps only its hash and does not show it again.</p>
      <pre class="body">{{ credential.value.token }}</pre>
    </template>
    <template v-else>
      <h2>authorized_keys line of {{ credential.machine }}</h2>
      <p>
        Append this line to <code>~/.ssh/authorized_keys</code> of the system user that runs the hub. The line restricts the key
        to <code>mailbox-hub relay</code>. The hub does not modify authorized_keys itself.
      </p>
      <pre class="body">{{ credential.value.authorized_key }}</pre>
    </template>
    <div class="actions"><button type="button" @click="credential = null">Done</button></div>
  </div>
  <table>
    <thead>
      <tr><th>Machine</th><th>State</th><th>Registered</th><th>Pending reviews</th><th>Owners</th><th /></tr>
    </thead>
    <tbody>
      <tr v-for="machine in machines" :key="machine.id">
        <td><RouterLink :to="{ name: 'machine', params: { id: machine.id } }">{{ machine.id }}</RouterLink></td>
        <td :class="machine.online ? 'ok' : 'muted'">{{ machine.online ? 'online' : 'offline' }}</td>
        <td>{{ formatTime(machine.created_at) }}</td>
        <td>{{ machine.pending_reviews }}</td>
        <td>
          <div v-for="owner in machine.owners" :key="owner">
            {{ owner }}
            <button type="button" :disabled="busy || password === ''" :aria-label="`Remove ${owner} as an owner of ${machine.id}`" @click="removeOwner(machine.id, owner)">×</button>
          </div>
          <div class="actions">
            <select v-model="ownerChoice[machine.id]" :aria-label="`New owner of ${machine.id}`">
              <option v-for="name in userNames.filter((n) => !machine.owners.includes(n))" :key="name" :value="name">{{ name }}</option>
            </select>
            <button type="button" :disabled="busy || password === '' || !ownerChoice[machine.id]" @click="addOwner(machine.id)">Add owner</button>
          </div>
        </td>
        <td>
          <div class="actions">
            <button type="button" :disabled="busy || password === ''" @click="replaceToken(machine.id)">New token</button>
            <button type="button" class="danger" :disabled="busy || password === ''" @click="remove(machine.id)">Remove</button>
          </div>
        </td>
      </tr>
    </tbody>
  </table>
  <form class="card" @submit.prevent="add">
    <h2>Register a machine</h2>
    <label>Machine ID <input v-model="newId" required pattern="[a-z0-9-]{1,32}" /></label>
    <label>
      SSH public key, for the SSH transport. Leave empty for a token.
      <textarea v-model="newKey" class="mono" rows="3" spellcheck="false" placeholder="ssh-ed25519 AAAA... (the .pub file, never the private key)" />
    </label>
    <div class="actions"><button type="submit" class="primary" :disabled="busy || password === ''">Register</button></div>
  </form>
</template>
