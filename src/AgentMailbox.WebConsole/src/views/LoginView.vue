<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import { api, type RegistrationStatus } from '../api'
import { errorText, safeNextPath } from '../format'
import { setSession } from '../session'

const route = useRoute()
const router = useRouter()
const user = ref(typeof route.query.user === 'string' ? route.query.user : '')
const password = ref('')
const error = ref('')
const busy = ref(false)
const registration = ref<RegistrationStatus | null>(null)

onMounted(async () => {
  try {
    registration.value = await api.registration()
  } catch {
    // The link to registration is optional; login works without it.
  }
})

async function submit() {
  busy.value = true
  error.value = ''
  try {
    setSession(await api.login(user.value, password.value))
    password.value = ''
    await router.replace(safeNextPath(route.query.next))
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <form class="card login" @submit.prevent="submit">
    <h1>Agent Mailbox</h1>
    <label>User <input v-model="user" autocomplete="username" required /></label>
    <label>Password <input v-model="password" type="password" autocomplete="current-password" required /></label>
    <p v-if="error" class="error">{{ error }}</p>
    <button type="submit" :disabled="busy">Log in</button>
    <p v-if="registration?.first" class="notice">The hub has no users yet. <RouterLink to="/register">Register</RouterLink> the first user, who becomes the administrator.</p>
    <p v-else-if="registration?.open" class="muted">No account? <RouterLink to="/register">Register</RouterLink></p>
  </form>
</template>
