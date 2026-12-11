<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'

import { api, type SessionEntry } from '../api'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'
import { session, setSession } from '../session'

const { t } = useI18n()
const router = useRouter()
const current = ref('')
const next = ref('')
const repeat = ref('')
const error = ref('')
const busy = ref(false)
const sessions = ref<SessionEntry[]>([])
const sessionError = ref('')

async function loadSessions() {
  try {
    sessions.value = await api.sessions()
    sessionError.value = ''
  } catch (e) {
    sessionError.value = errorText(e)
  }
}

onMounted(loadSessions)

async function endSession(id: string) {
  try {
    await api.removeSession(id)
    ElMessage.success(t('account.sessionEnded'))
  } catch (e) {
    ElMessage.error(errorText(e))
  }
  await loadSessions()
}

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
  <el-card shadow="never" class="account-sessions">
    <template #header>{{ t('account.sessions') }}</template>
    <p class="hint">{{ t('account.sessionsHint') }}</p>
    <el-alert v-if="sessionError" type="error" :title="sessionError" :closable="false" show-icon class="stack" />
    <el-table :data="sessions">
      <el-table-column :label="t('account.client')" min-width="260">
        <template #default="{ row }">
          <span class="session-client">{{ row.client || '-' }}</span>
          <el-tag v-if="row.current" size="small" type="success" class="session-current">{{ t('account.thisSession') }}</el-tag>
        </template>
      </el-table-column>
      <el-table-column :label="t('account.loggedIn')" width="190">
        <template #default="{ row }">{{ formatTime(row.created_at) }}</template>
      </el-table-column>
      <el-table-column :label="t('account.lastSeen')" width="190">
        <template #default="{ row }">{{ formatTime(row.last_seen) }}</template>
      </el-table-column>
      <el-table-column :label="t('account.expires')" width="190">
        <template #default="{ row }">{{ row.expires_at ? formatTime(row.expires_at) : t('account.never') }}</template>
      </el-table-column>
      <el-table-column width="110">
        <template #default="{ row }">
          <el-button v-if="!row.current" size="small" type="danger" plain @click="endSession(row.id)">{{ t('account.endSession') }}</el-button>
        </template>
      </el-table-column>
    </el-table>
  </el-card>
</template>
