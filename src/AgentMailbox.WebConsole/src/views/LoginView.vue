<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import { api } from '../api'
import { errorText, safeNextPath } from '../format'
import { setSession } from '../session'

const route = useRoute()
const router = useRouter()
const user = ref('')
const password = ref('')
const error = ref('')
const busy = ref(false)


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
  </form>
</template>
