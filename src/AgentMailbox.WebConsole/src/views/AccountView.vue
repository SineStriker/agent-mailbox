<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'

import { api } from '../api'
import { errorText } from '../format'
import { session, setSession } from '../session'

const router = useRouter()
const current = ref('')
const next = ref('')
const repeat = ref('')
const error = ref('')
const busy = ref(false)

async function change() {
  error.value = ''
  if (next.value !== repeat.value) {
    error.value = 'The new passwords differ.'
    return
  }
  busy.value = true
  try {
    await api.changePassword(current.value, next.value)
    // The hub ends every session of the user when the password changes.
    setSession(null)
    await router.push({ name: 'login' })
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
    current.value = ''
  }
}
</script>

<template>
  <h1>Account</h1>
  <p class="muted">User {{ session?.user }}{{ session?.admin ? ', administrator' : '' }}.</p>
  <form class="card" @submit.prevent="change">
    <h2>Change password</h2>
    <label>Current password <input v-model="current" type="password" autocomplete="current-password" required /></label>
    <label>New password <input v-model="next" type="password" autocomplete="new-password" required /></label>
    <label>Repeat new password <input v-model="repeat" type="password" autocomplete="new-password" required /></label>
    <p class="muted">Changing the password ends every session of this user, including this one.</p>
    <p v-if="error" class="error">{{ error }}</p>
    <div class="actions"><button type="submit" class="primary" :disabled="busy">Change password</button></div>
  </form>
</template>
