<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'

import { api, type HubSettings, type UserEntry } from '../api'
import ListPager from '../components/ListPager.vue'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'
import { readPaging, slicePage } from '../paging'
import { session } from '../session'
import AdminPassword from './AdminPassword.vue'
import { confirmAction } from './confirm'

const { t } = useI18n()
const route = useRoute()
const users = ref<UserEntry[]>([])
const shownUsers = computed(() => slicePage(users.value, readPaging(route.query)))
const password = ref('')
const error = ref('')
const busy = ref(false)
const newName = ref('')
const newPassword = ref('')
const resetting = ref('')
const resetPassword = ref('')
const settings = ref<HubSettings | null>(null)

async function load() {
  try {
    users.value = await api.users()
    settings.value = await api.settings()
  } catch (e) {
    error.value = errorText(e)
  }
}

async function run(action: () => Promise<void>, done: () => string) {
  busy.value = true
  error.value = ''
  try {
    await action()
    ElMessage.success(done())
    await load()
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}

function add() {
  const name = newName.value.trim()
  return run(async () => {
    await api.addUser(name, newPassword.value, password.value)
    newName.value = ''
    newPassword.value = ''
  }, () => t('users.added', { name }))
}

function reset() {
  const name = resetting.value
  return run(async () => {
    await api.resetPassword(name, resetPassword.value, password.value)
    resetting.value = ''
    resetPassword.value = ''
  }, () => t('users.resetDone', { name }))
}

async function remove(name: string) {
  if (await confirmAction(t('users.removeConfirm', { name }))) {
    await run(() => api.removeUser(name, password.value), () => t('users.removed', { name }))
  }
}

function setRegistration(allowed: boolean) {
  return run(async () => {
    settings.value = await api.setSettings({ registration: allowed }, password.value)
  }, () => (allowed ? t('users.allowedNotice') : t('users.disallowedNotice')))
}

/** Returns whether the console may change the user. Administrators and the current user are changed with mailbox-hub only. */
const changeable = (user: UserEntry) => user.role !== 'admin' && user.name !== session.value?.user

onMounted(load)
</script>

<template>
  <h1 class="page-title">{{ t('users.title') }}</h1>
  <p class="hint">{{ t('users.rolesHint', { cmd: 'mailbox-hub user role' }) }}</p>
  <AdminPassword v-model="password" />
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />
  <el-table :data="shownUsers">
    <el-table-column prop="name" :label="t('common.user')" />
    <el-table-column :label="t('users.role')">
      <template #default="{ row }">
        <el-tag size="small" :type="row.role === 'admin' ? 'warning' : 'info'">{{ valueLabel('role', row.role) }}</el-tag>
      </template>
    </el-table-column>
    <el-table-column :label="t('common.created')" width="190">
      <template #default="{ row }">{{ formatTime(row.created_at) }}</template>
    </el-table-column>
    <el-table-column :label="t('users.owns')">
      <template #default="{ row }">{{ row.machines.join(', ') }}</template>
    </el-table-column>
    <el-table-column width="230">
      <template #default="{ row }">
        <template v-if="changeable(row)">
          <el-button size="small" :disabled="busy" @click="resetting = row.name">{{ t('users.resetPassword') }}</el-button>
          <el-button size="small" type="danger" plain :disabled="busy || password === ''" @click="remove(row.name)">{{ t('common.remove') }}</el-button>
        </template>
      </template>
    </el-table-column>
  </el-table>
  <ListPager :total="users.length" />

  <el-dialog :model-value="resetting !== ''" :title="t('users.resetTitle', { name: resetting })" width="26rem" @close="resetting = ''">
    <el-form label-position="top" @submit.prevent="reset">
      <el-form-item :label="t('users.newPassword')">
        <el-input v-model="resetPassword" type="password" show-password autocomplete="new-password" />
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="resetting = ''">{{ t('common.cancel') }}</el-button>
      <el-button type="primary" :loading="busy" :disabled="password === '' || resetPassword === ''" @click="reset">{{ t('users.reset') }}</el-button>
    </template>
  </el-dialog>

  <el-card v-if="settings" shadow="never" class="stack">
    <template #header>{{ t('users.registration') }}</template>
    <p class="hint">
      {{ settings.registration ? t('users.registrationAllowed') : t('users.registrationNotAllowed', { cmd: 'mailbox-hub user add' }) }}
    </p>
    <el-button :type="settings.registration ? 'warning' : 'primary'" plain :loading="busy" :disabled="password === ''" @click="setRegistration(!settings.registration)">
      {{ settings.registration ? t('users.disallow') : t('users.allow') }}
    </el-button>
  </el-card>

  <el-card shadow="never" class="stack">
    <template #header>{{ t('users.addTitle') }}</template>
    <el-form label-position="top" @submit.prevent="add">
      <el-form-item :label="t('users.name')">
        <el-input v-model="newName" required pattern="[a-z0-9\-]{1,32}" :placeholder="t('register.nameRule')" />
      </el-form-item>
      <el-form-item :label="t('common.password')">
        <el-input v-model="newPassword" type="password" show-password autocomplete="new-password" required :placeholder="t('register.passwordRule')" />
      </el-form-item>
      <el-button type="primary" native-type="submit" :loading="busy" :disabled="password === ''">{{ t('users.add') }}</el-button>
    </el-form>
  </el-card>
</template>
