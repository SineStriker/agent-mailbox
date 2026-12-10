<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'

import { api, ApiError, type ReviewEntry } from '../api'
import { editOf, errorText, formatTime, recipients } from '../format'

/** The interval of the automatic refresh while no item is being edited or rejected. */
const refreshInterval = 10_000

const items = ref<ReviewEntry[]>([])
const selectedId = ref<string | null>(null)
const mode = ref<'view' | 'edit' | 'reject'>('view')
const subject = ref('')
const body = ref('')
const comment = ref('')
const error = ref('')
const notice = ref('')
const busy = ref(false)
let timer: ReturnType<typeof setInterval> | undefined

const selected = computed(() => items.value.find((item) => item.item_id === selectedId.value) ?? null)

async function refresh() {
  try {
    items.value = await api.reviewItems()
    if (selected.value === null) {
      selectedId.value = items.value[0]?.item_id ?? null
      mode.value = 'view'
    }
  } catch (e) {
    error.value = errorText(e)
  }
}

function select(item: ReviewEntry) {
  selectedId.value = item.item_id
  mode.value = 'view'
  error.value = ''
}

function startEdit() {
  if (selected.value) {
    subject.value = selected.value.message.subject
    body.value = selected.value.message.body ?? ''
    mode.value = 'edit'
  }
}

function startReject() {
  comment.value = ''
  mode.value = 'reject'
}

/** Runs a decision, then removes the item. An item decided elsewhere is removed as well. */
async function decide(action: () => Promise<void>, done: string) {
  const item = selected.value
  if (!item) {
    return
  }
  busy.value = true
  error.value = ''
  try {
    await action()
    notice.value = `${done}: ${item.message.subject}`
  } catch (e) {
    if (!(e instanceof ApiError && (e.code === 'already_decided' || e.code === 'not_found'))) {
      error.value = errorText(e)
      return
    }
    notice.value = `Already decided elsewhere: ${item.message.subject}`
  } finally {
    busy.value = false
  }
  selectedId.value = null
  await refresh()
}

function approve() {
  const item = selected.value
  if (item) {
    void decide(() => api.approve(item.item_id), 'Approved')
  }
}

function approveEdited() {
  const item = selected.value
  if (!item) {
    return
  }
  const edit = editOf(item.message, subject.value, body.value)
  if (edit === undefined) {
    error.value = 'The message is unchanged. Use Approve to approve it as is.'
    return
  }
  void decide(() => api.approve(item.item_id, edit), 'Approved with edits')
}

function reject() {
  const item = selected.value
  if (item) {
    void decide(() => api.reject(item.item_id, comment.value), 'Rejected')
  }
}

onMounted(async () => {
  await refresh()
  timer = setInterval(() => {
    if (mode.value === 'view' && !busy.value) {
      void refresh()
    }
  }, refreshInterval)
})

onUnmounted(() => clearInterval(timer))
</script>

<template>
  <h1>Review queue</h1>
  <p v-if="notice" class="notice">{{ notice }}</p>
  <p v-if="items.length === 0" class="muted">No pending review items.</p>
  <div v-else class="split">
    <ul class="list">
      <li v-for="item in items" :key="item.item_id" :class="{ active: item.item_id === selectedId }" @click="select(item)">
        <div><span class="tag">{{ item.stage }}</span> {{ item.machine }} · {{ formatTime(item.created_at) }}</div>
        <div class="subject">{{ item.message.subject }}</div>
        <div class="muted">{{ item.message.from }} → {{ recipients(item.message).join(', ') }}</div>
      </li>
    </ul>

    <section v-if="selected" class="card detail">
      <dl>
        <dt>Review</dt><dd>{{ selected.stage }} on {{ selected.machine }}</dd>
        <dt>From</dt><dd>{{ selected.message.from }}</dd>
        <dt>To</dt><dd>{{ selected.message.to.join(', ') }}</dd>
        <template v-if="selected.message.cc?.length">
          <dt>Cc</dt><dd>{{ selected.message.cc.join(', ') }}</dd>
        </template>
        <dt>Kind</dt><dd>{{ selected.message.kind }}</dd>
        <dt>Date</dt><dd>{{ formatTime(selected.message.created_at) }}</dd>
        <dt>Message</dt><dd class="mono">{{ selected.message.id }}</dd>
      </dl>

      <template v-if="mode === 'edit'">
        <label>Subject <input v-model="subject" /></label>
        <label>Body <textarea v-model="body" rows="16" /></label>
      </template>
      <template v-else>
        <h2>{{ selected.message.subject }}</h2>
        <!-- The body is untrusted text and is rendered only through text interpolation, never as HTML. -->
        <pre class="body">{{ selected.message.body ?? '' }}</pre>
      </template>

      <label v-if="mode === 'reject'">Comment for the sender <textarea v-model="comment" rows="4" /></label>
      <p v-if="error" class="error">{{ error }}</p>

      <div class="actions">
        <template v-if="mode === 'view'">
          <button type="button" class="primary" :disabled="busy" @click="approve">Approve</button>
          <button type="button" :disabled="busy" @click="startEdit">Edit…</button>
          <button type="button" class="danger" :disabled="busy" @click="startReject">Reject…</button>
        </template>
        <template v-else-if="mode === 'edit'">
          <button type="button" class="primary" :disabled="busy" @click="approveEdited">Approve with edits</button>
          <button type="button" :disabled="busy" @click="mode = 'view'">Cancel</button>
        </template>
        <template v-else>
          <button type="button" class="danger" :disabled="busy" @click="reject">Reject</button>
          <button type="button" :disabled="busy" @click="mode = 'view'">Cancel</button>
        </template>
      </div>
    </section>
  </div>
</template>
