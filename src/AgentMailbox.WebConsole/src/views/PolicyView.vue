<script setup lang="ts">
import { onMounted, ref } from 'vue'

import { api } from '../api'
import { errorText } from '../format'

const props = defineProps<{ machine: string }>()

const text = ref('')
const saved = ref('')
const error = ref('')
const notice = ref('')
const busy = ref(false)

onMounted(async () => {
  try {
    saved.value = await api.policy(props.machine)
    text.value = saved.value
  } catch (e) {
    error.value = errorText(e)
  }
})

async function save() {
  busy.value = true
  error.value = ''
  notice.value = ''
  try {
    saved.value = await api.setPolicy(props.machine, text.value)
    text.value = saved.value
    notice.value = 'Saved.'
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <h1>Review policy of {{ machine }}</h1>
  <p class="muted">
    The policy has an outbound and an inbound part. Each part has a default of <code>auto</code> or <code>review</code>
    and ordered rules; the first matching rule applies. See docs/Review.md section 3.
  </p>
  <textarea v-model="text" class="mono" rows="24" spellcheck="false" />
  <p v-if="error" class="error">{{ error }}</p>
  <p v-if="notice" class="notice">{{ notice }}</p>
  <div class="actions">
    <button type="button" class="primary" :disabled="busy || text === saved" @click="save">Save</button>
    <button type="button" :disabled="busy || text === saved" @click="text = saved">Discard changes</button>
  </div>
</template>
