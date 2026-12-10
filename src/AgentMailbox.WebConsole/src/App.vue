<script setup lang="ts">
import { useRouter } from 'vue-router'

import { api } from './api'
import { session, setSession } from './session'

const router = useRouter()

async function logout() {
  try {
    await api.logout()
  } finally {
    setSession(null)
    await router.push({ name: 'login' })
  }
}
</script>

<template>
  <header v-if="session" class="topbar">
    <strong>Agent Mailbox</strong>
    <nav>
      <RouterLink to="/">Overview</RouterLink>
      <RouterLink to="/review">Review</RouterLink>
      <RouterLink to="/messages">Messages</RouterLink>
      <template v-if="session.admin">
        <RouterLink to="/admin/users">Users</RouterLink>
        <RouterLink to="/admin/machines">All machines</RouterLink>
        <RouterLink to="/admin/audit">Audit</RouterLink>
      </template>
    </nav>
    <span class="spacer" />
    <RouterLink to="/account" class="muted">{{ session.user }}</RouterLink>
    <button type="button" @click="logout">Log out</button>
  </header>
  <main>
    <RouterView />
  </main>
</template>
