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
const displayName = ref(session.value?.display_name ?? '')
const savingName = ref(false)

async function saveDisplayName() {
  savingName.value = true
  try {
    const saved = await api.setDisplayName(displayName.value.trim())
    displayName.value = saved.display_name
    if (session.value) {
      session.value.display_name = saved.display_name
    }
    ElMessage.success(t('account.nameSaved'))
  } catch (e) {
    ElMessage.error(errorText(e))
  } finally {
    savingName.value = false
  }
}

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
  <section class="panel">
    <div class="identity stack">
      <span class="identity-avatar" :class="{ admin: session?.admin }">{{ (session?.display_name || session?.user || '').slice(0, 1).toUpperCase() }}</span>
      <div class="identity-text">
        <span class="identity-name">
          {{ session?.display_name || session?.user }}
          <span class="chip" :class="session?.role === 'root' ? 'chip-danger' : session?.admin ? 'chip-warning' : 'chip-muted'">{{ valueLabel('role', session?.role ?? (session?.admin ? 'admin' : 'user')) }}</span>
        </span>
        <span v-if="session?.display_name" class="identity-sub mono">{{ session?.user }}</span>
      </div>
    </div>
    <el-form label-position="top" class="account-name-form" @submit.prevent="saveDisplayName">
      <el-form-item :label="t('users.displayName')">
        <el-input v-model="displayName" maxlength="64" :placeholder="session?.user" />
      </el-form-item>
      <el-button type="primary" native-type="submit" :loading="savingName" :disabled="displayName.trim() === (session?.display_name ?? '')">{{ t('common.save') }}</el-button>
    </el-form>
  </section>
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
