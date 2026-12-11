<script setup lang="ts">
import { onMounted, ref } from 'vue'

import { api, type HubSettings, type UserEntry } from '../api'
import { errorText, formatTime } from '../format'
import { session } from '../session'
import AdminPassword from './AdminPassword.vue'

const users = ref<UserEntry[]>([])
const password = ref('')
const error = ref('')
const notice = ref('')
const busy = ref(false)
const newName = ref('')
const newPassword = ref('')
const resetting = ref('')
const resetPassword = ref('')
const settings = ref<HubSettings | null>(null)

async function load() {
  try {
    users.value = await api.users()
    settings.value = await api.settings()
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
  const name = newName.value.trim()
  return run(async () => {
    await api.addUser(name, newPassword.value, password.value)
    newName.value = ''
    newPassword.value = ''
  }, `User ${name} added.`)
}

function reset() {
  const name = resetting.value
  return run(async () => {
    await api.resetPassword(name, resetPassword.value, password.value)
    resetting.value = ''
    resetPassword.value = ''
  }, `Password of ${name} reset. The sessions of ${name} have ended.`)
}

function setRegistration(allowed: boolean) {
  return run(async () => {
    settings.value = await api.setSettings({ registration: allowed }, password.value)
  }, allowed ? 'Registration is allowed. Registered users are ordinary users without machines.' : 'Registration is not allowed.')
}

function remove(name: string) {
  if (window.confirm(`Remove user ${name} and the ownerships of ${name}?`)) {
    return run(() => api.removeUser(name, password.value), `User ${name} removed.`)
  }
}

/** Returns whether the console may change the user. Administrators and the current user are changed with mailbox-hub only. */
const changeable = (user: UserEntry) => user.role !== 'admin' && user.name !== session.value?.user

onMounted(load)
</script>

<template>
  <h1>Users</h1>
  <p class="muted">Roles are changed on the hub host with <code>mailbox-hub user role</code>. Administrators are changed there as well.</p>
  <AdminPassword v-model="password" />
  <p v-if="error" class="error">{{ error }}</p>
  <p v-if="notice" class="notice">{{ notice }}</p>
  <table>
    <thead>
      <tr><th>User</th><th>Role</th><th>Created</th><th>Owns</th><th /></tr>
    </thead>
    <tbody>
      <tr v-for="user in users" :key="user.name">
        <td>{{ user.name }}</td>
        <td>{{ user.role }}</td>
        <td>{{ formatTime(user.created_at) }}</td>
        <td>{{ user.machines.join(', ') }}</td>
        <td>
          <div v-if="changeable(user)" class="actions">
            <button type="button" :disabled="busy" @click="resetting = user.name">Reset password</button>
            <button type="button" class="danger" :disabled="busy || password === ''" @click="remove(user.name)">Remove</button>
          </div>
        </td>
      </tr>
    </tbody>
  </table>
  <form v-if="resetting" class="card" @submit.prevent="reset">
    <h2>Reset the password of {{ resetting }}</h2>
    <label>New password <input v-model="resetPassword" type="password" autocomplete="new-password" required /></label>
    <div class="actions">
      <button type="submit" class="primary" :disabled="busy || password === ''">Reset</button>
      <button type="button" @click="resetting = ''">Cancel</button>
    </div>
  </form>
  <div v-if="settings" class="card">
    <h2>Registration</h2>
    <p>{{ settings.registration ? 'Allowed. Anyone who can open the console can register as an ordinary user.' : 'Not allowed. Users are added on this page or with mailbox-hub user add.' }}</p>
    <div class="actions">
      <button type="button" :disabled="busy || password === ''" @click="setRegistration(!settings.registration)">
        {{ settings.registration ? 'Disallow registration' : 'Allow registration' }}
      </button>
    </div>
  </div>
  <form class="card" @submit.prevent="add">
    <h2>Add a user</h2>
    <label>Name <input v-model="newName" required pattern="[a-z0-9-]{1,32}" /></label>
    <label>Password <input v-model="newPassword" type="password" autocomplete="new-password" required /></label>
    <div class="actions"><button type="submit" class="primary" :disabled="busy || password === ''">Add</button></div>
  </form>
</template>
