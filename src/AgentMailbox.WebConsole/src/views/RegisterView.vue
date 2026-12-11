<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'

import { api, type RegistrationStatus } from '../api'
import { errorText } from '../format'

const router = useRouter()
const name = ref('')
const password = ref('')
const repeated = ref('')
const error = ref('')
const busy = ref(false)
const status = ref<RegistrationStatus | null>(null)

onMounted(async () => {
  try {
    status.value = await api.registration()
  } catch (e) {
    error.value = errorText(e)
  }
})

async function submit() {
  if (password.value !== repeated.value) {
    error.value = 'The passwords differ.'
    return
  }
  busy.value = true
  error.value = ''
  try {
    const user = name.value.trim()
    await api.register(user, password.value)
    password.value = ''
    repeated.value = ''
    await router.replace({ name: 'login', query: { user } })
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <form class="card login" @submit.prevent="submit">
    <h1>Register</h1>
    <template v-if="status?.open">
      <p v-if="status.first" class="notice">The hub has no users. The user registered here becomes the administrator of the hub.</p>
      <label>User <input v-model="name" autocomplete="username" required pattern="[a-z0-9-]{1,32}" /></label>
      <label>Password <input v-model="password" type="password" autocomplete="new-password" required minlength="8" /></label>
      <label>Repeat password <input v-model="repeated" type="password" autocomplete="new-password" required /></label>
      <p v-if="error" class="error">{{ error }}</p>
      <button type="submit" :disabled="busy">Register</button>
    </template>
    <template v-else-if="status">
      <p>Registration is not allowed. Ask an administrator for an account.</p>
    </template>
    <p v-else-if="error" class="error">{{ error }}</p>
    <p class="muted"><RouterLink to="/login">Log in</RouterLink></p>
  </form>
</template>
