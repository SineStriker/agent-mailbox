<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'

import { api, type AdminMachineEntry, type MachineCredential, type UserEntry } from '../api'
import ListPager from '../components/ListPager.vue'
import { errorText, formatTime, sshTagType } from '../format'
import { valueLabel } from '../i18n'
import { readPaging, slicePage } from '../paging'
import AdminPassword from './AdminPassword.vue'
import { confirmAction } from './confirm'

const { t } = useI18n()
const route = useRoute()
const machines = ref<AdminMachineEntry[]>([])
const shownMachines = computed(() => slicePage(machines.value, readPaging(route.query)))
const users = ref<UserEntry[]>([])
const password = ref('')
const error = ref('')
const busy = ref(false)
const newId = ref('')
const newKey = ref('')
const credential = ref<{ machine: string; value: MachineCredential } | null>(null)
const ownerChoice = ref<Record<string, string>>({})

const userNames = computed(() => users.value.map((user) => user.name))

async function load() {
  try {
    ;[machines.value, users.value] = await Promise.all([api.allMachines(), api.users()])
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
  const id = newId.value.trim()
  return run(async () => {
    credential.value = { machine: id, value: await api.addMachine(id, password.value, newKey.value.trim() || undefined) }
    newId.value = ''
    newKey.value = ''
  }, () => t('machines.registeredNotice', { id }))
}

async function replaceToken(id: string) {
  if (await confirmAction(t('machines.tokenConfirm', { id }))) {
    await run(async () => {
      credential.value = { machine: id, value: await api.replaceToken(id, password.value) }
    }, () => t('machines.tokenIssued', { id }))
  }
}

async function remove(id: string) {
  if (await confirmAction(t('machines.removeConfirm', { id }))) {
    await run(() => api.removeMachine(id, password.value), () => t('machines.removed', { id }))
  }
}

function addOwner(id: string) {
  const user = ownerChoice.value[id]
  if (user) {
    return run(() => api.addOwner(id, user, password.value), () => t('machines.ownerAdded', { user, id }))
  }
}

function removeOwner(id: string, user: string) {
  return run(() => api.removeOwner(id, user, password.value), () => t('machines.ownerRemoved', { user, id }))
}

onMounted(load)
</script>

<template>
  <h1 class="page-title">{{ t('machines.title') }}</h1>
  <AdminPassword v-model="password" />
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />

  <el-dialog
    :model-value="credential !== null"
    :title="credential?.value.token ? t('machines.tokenTitle', { id: credential?.machine }) : t('machines.keyTitle', { id: credential?.machine })"
    width="40rem"
    :close-on-click-modal="false"
    @close="credential = null"
  >
    <template v-if="credential">
      <p class="hint">{{ credential.value.token ? t('machines.tokenHint', { id: credential.machine }) : t('machines.keyHint') }}</p>
      <pre class="body-text mono">{{ credential.value.token ?? credential.value.authorized_key }}</pre>
    </template>
    <template #footer>
      <el-button type="primary" @click="credential = null">{{ t('common.done') }}</el-button>
    </template>
  </el-dialog>

  <el-table :data="shownMachines">
    <el-table-column :label="t('common.machine')">
      <template #default="{ row }">
        <RouterLink :to="{ name: 'machine', params: { id: row.id } }">{{ row.id }}</RouterLink>
      </template>
    </el-table-column>
    <el-table-column :label="t('common.state')" width="100">
      <template #default="{ row }">
        <el-tag size="small" :type="row.online ? 'success' : 'info'">{{ valueLabel('state', row.online ? 'online' : 'offline') }}</el-tag>
      </template>
    </el-table-column>
    <el-table-column :label="t('machines.access')" width="170">
      <template #default="{ row }">
        <el-tag v-if="row.ssh" size="small" :type="sshTagType(row.ssh)">{{ valueLabel('ssh', row.ssh) }}</el-tag>
        <span v-else>{{ t('machines.token') }}</span>
      </template>
    </el-table-column>
    <el-table-column :label="t('machines.registered')" width="190">
      <template #default="{ row }">{{ formatTime(row.created_at) }}</template>
    </el-table-column>
    <el-table-column prop="pending_reviews" :label="t('common.pendingReviews')" width="110" />
    <el-table-column :label="t('machines.owners')" min-width="260">
      <template #default="{ row }">
        <el-tag
          v-for="owner in row.owners"
          :key="owner"
          :closable="!busy && password !== ''"
          :aria-label="t('machines.removeOwner', { user: owner, id: row.id })"
          class="owner-tag"
          @close="removeOwner(row.id, owner)"
        >{{ owner }}</el-tag>
        <div class="toolbar owner-add">
          <el-select v-model="ownerChoice[row.id]" size="small" :placeholder="t('machines.newOwner')" :aria-label="t('machines.newOwner')">
            <el-option v-for="name in userNames.filter((n) => !row.owners.includes(n))" :key="name" :label="name" :value="name" />
          </el-select>
          <el-button size="small" :disabled="busy || password === '' || !ownerChoice[row.id]" @click="addOwner(row.id)">{{ t('machines.addOwner') }}</el-button>
        </div>
      </template>
    </el-table-column>
    <el-table-column width="230">
      <template #default="{ row }">
        <el-button size="small" :disabled="busy || password === ''" @click="replaceToken(row.id)">{{ t('machines.newToken') }}</el-button>
        <el-button size="small" type="danger" plain :disabled="busy || password === ''" @click="remove(row.id)">{{ t('common.remove') }}</el-button>
      </template>
    </el-table-column>
  </el-table>
  <ListPager :total="machines.length" />
  <p class="hint">{{ t('machines.sshHint') }}</p>

  <el-card shadow="never" class="stack">
    <template #header>{{ t('machines.registerTitle') }}</template>
    <el-form label-position="top" @submit.prevent="add">
      <el-form-item :label="t('machines.id')">
        <el-input v-model="newId" required pattern="[a-z0-9\-]{1,32}" />
      </el-form-item>
      <el-form-item :label="t('machines.sshKey')">
        <el-input v-model="newKey" type="textarea" class="mono" :rows="3" spellcheck="false" :placeholder="t('machines.sshKeyPlaceholder')" />
      </el-form-item>
      <el-button type="primary" native-type="submit" :loading="busy" :disabled="password === ''">{{ t('machines.register') }}</el-button>
    </el-form>
  </el-card>
</template>
