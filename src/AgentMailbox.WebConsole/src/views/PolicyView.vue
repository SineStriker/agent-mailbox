<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api } from '../api'
import { errorText } from '../format'

const props = defineProps<{ machine: string }>()

const { t } = useI18n()
const text = ref('')
const saved = ref('')
const error = ref('')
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
  try {
    saved.value = await api.setPolicy(props.machine, text.value)
    text.value = saved.value
    ElMessage.success(t('policy.saved'))
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <h1 class="page-title">{{ t('policy.title', { machine }) }}</h1>
  <p class="hint">{{ t('policy.hint') }}</p>
  <el-input v-model="text" type="textarea" class="mono" :rows="24" spellcheck="false" />
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />
  <div class="actions">
    <el-button type="primary" :loading="busy" :disabled="text === saved" @click="save">{{ t('common.save') }}</el-button>
    <el-button :disabled="busy || text === saved" @click="text = saved">{{ t('policy.discard') }}</el-button>
  </div>
</template>
