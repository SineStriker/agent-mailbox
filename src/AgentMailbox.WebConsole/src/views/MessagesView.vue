<script setup lang="ts">
import { onMounted, ref } from 'vue'

import { api, type MessageEntry } from '../api'
import { errorText, formatTime } from '../format'

const messages = ref<MessageEntry[]>([])
const machine = ref('')
const text = ref('')
const error = ref('')
const busy = ref(false)
const more = ref(false)
const pageSize = 50

async function load(append: boolean) {
  busy.value = true
  error.value = ''
  try {
    const before = append ? messages.value.at(-1)?.id : undefined
    const page = await api.messages({ machine: machine.value.trim(), q: text.value.trim(), before, limit: pageSize })
    messages.value = append ? [...messages.value, ...page] : page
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
  <h1>Messages</h1>
  <p class="muted">Messages that involve a machine of this user, or all messages for an administrator. Newest first.</p>
  <form class="actions" @submit.prevent="load(false)">
    <input v-model="machine" placeholder="Machine" aria-label="Machine" />
    <input v-model="text" placeholder="Text in subject, body or address" aria-label="Text" />
    <button type="submit" :disabled="busy">Search</button>
  </form>
  <p v-if="error" class="error">{{ error }}</p>
  <p v-else-if="messages.length === 0 && !busy" class="muted">No messages.</p>
  <table v-else>
    <thead>
      <tr><th>Submitted</th><th>From</th><th>To</th><th>Kind</th><th>Subject</th><th>Status</th></tr>
    </thead>
    <tbody>
      <tr v-for="message in messages" :key="message.id">
        <td>{{ formatTime(message.submitted_at) }}</td>
        <td>{{ message.from }}</td>
        <td>{{ [...message.to, ...(message.cc ?? [])].join(', ') }}</td>
        <td><span class="tag">{{ message.kind }}</span></td>
        <td><RouterLink :to="{ name: 'message', params: { id: message.id } }">{{ message.subject }}</RouterLink></td>
        <td>{{ [...new Set(message.recipients.map((r) => r.status))].join(', ') }}</td>
      </tr>
    </tbody>
  </table>
  <div v-if="more" class="actions">
    <button type="button" :disabled="busy" @click="load(true)">Older messages</button>
  </div>
</template>
