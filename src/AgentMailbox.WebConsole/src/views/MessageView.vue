<script setup lang="ts">
import { onMounted, ref } from 'vue'

import { api, type MessageEntry } from '../api'
import { errorText, formatTime } from '../format'

const props = defineProps<{ id: string }>()

const message = ref<MessageEntry | null>(null)
const error = ref('')

onMounted(async () => {
  try {
    message.value = await api.message(props.id)
  } catch (e) {
    error.value = errorText(e)
  }
})
</script>

<template>
  <p><RouterLink to="/messages">Messages</RouterLink></p>
  <p v-if="error" class="error">{{ error }}</p>
  <template v-if="message">
    <h1>{{ message.subject }}</h1>
    <div class="card">
      <dl>
        <dt>From</dt><dd>{{ message.from }}</dd>
        <dt>To</dt><dd>{{ message.to.join(', ') }}</dd>
        <template v-if="message.cc && message.cc.length > 0"><dt>Cc</dt><dd>{{ message.cc.join(', ') }}</dd></template>
        <dt>Kind</dt><dd>{{ message.kind }}</dd>
        <dt>Created</dt><dd>{{ formatTime(message.created_at) }}</dd>
        <dt>Submitted</dt><dd>{{ formatTime(message.submitted_at) }}</dd>
        <dt>ID</dt><dd class="mono">{{ message.id }}</dd>
        <dt>Thread</dt><dd class="mono">{{ message.thread }}</dd>
        <template v-if="message.in_reply_to"><dt>In reply to</dt><dd class="mono">{{ message.in_reply_to }}</dd></template>
      </dl>
      <p class="muted">The content as submitted by the sender. An edit made in review applies to the delivered copies only.</p>
      <div class="body">{{ message.body }}</div>
    </div>
    <h2>Recipients</h2>
    <table>
      <thead>
        <tr><th>Recipient</th><th>Status</th><th>Updated</th></tr>
      </thead>
      <tbody>
        <tr v-for="recipient in message.recipients" :key="recipient.address">
          <td>{{ recipient.address }}</td>
          <td>{{ recipient.status }}</td>
          <td>{{ formatTime(recipient.updated_at) }}</td>
        </tr>
      </tbody>
    </table>
  </template>
</template>
