<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'

import { api } from '../api'
import { errorText } from '../format'
import { valueLabel } from '../i18n'
import { session, setSession } from '../session'

const { t } = useI18n()
const router = useRouter()
const current = ref('')
const next = ref('')
const repeat = ref('')
const error = ref('')
const busy = ref(false)

async function change() {
  error.value = ''
  if (next.value !== repeat.value) {
    error.value = t('account.differ')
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
  <h1 class="page-title">{{ t('account.title') }}</h1>
  <el-descriptions :column="2" border size="small" class="stack">
    <el-descriptions-item :label="t('common.user')">{{ session?.user }}</el-descriptions-item>
    <el-descriptions-item :label="t('account.role')">{{ valueLabel('role', session?.admin ? 'admin' : 'user') }}</el-descriptions-item>
  </el-descriptions>
  <el-card shadow="never" class="stack">
    <template #header>{{ t('account.change') }}</template>
    <el-form label-position="top" @submit.prevent="change">
      <el-form-item :label="t('account.current')">
        <el-input v-model="current" type="password" show-password autocomplete="current-password" required />
      </el-form-item>
      <el-form-item :label="t('account.new')">
        <el-input v-model="next" type="password" show-password autocomplete="new-password" required />
      </el-form-item>
      <el-form-item :label="t('account.repeat')">
        <el-input v-model="repeat" type="password" show-password autocomplete="new-password" required />
      </el-form-item>
      <p class="hint">{{ t('account.endsSessions') }}</p>
      <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />
      <el-button type="primary" native-type="submit" :loading="busy">{{ t('account.change') }}</el-button>
    </el-form>
  </el-card>
</template>
