<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'

import { api, type AdminMachineEntry, type MachineCredential, type UserEntry } from '../api'
import AppIcon from '../components/AppIcon.vue'
import ListPager from '../components/ListPager.vue'
import { errorText, formatTime, sshTagType } from '../format'
import { valueLabel } from '../i18n'
import { readPaging, slicePage } from '../paging'
import { session } from '../session'
import { askPassword } from './confirm'

const { t } = useI18n()
const route = useRoute()
const machines = ref<AdminMachineEntry[]>([])
const shownMachines = computed(() => slicePage(machines.value, readPaging(route.query)))
const users = ref<UserEntry[]>([])
const error = ref('')
const busy = ref(false)
const registering = ref(false)
const form = reactive({ id: '', key: '', password: '' })
const credential = ref<{ machine: string; value: MachineCredential } | null>(null)

const userNames = computed(() => users.value.map((user) => user.name))

watch(registering, (open) => {
  if (!open) {
    Object.assign(form, { id: '', key: '', password: '' })
  }
})

async function load() {
  try {
    ;[machines.value, users.value] = await Promise.all([api.allMachines(), api.users()])
  } catch (e) {
    error.value = errorText(e)
  }
}

async function run(action: () => Promise<void>, done: string): Promise<boolean> {
  busy.value = true
  error.value = ''
  try {
    await action()
    ElMessage.success(done)
    await load()
    return true
  } catch (e) {
    ElMessage.error(errorText(e))
    return false
  } finally {
    busy.value = false
  }
}

/** Runs an action after the user enters the password. */
async function confirmed(message: string, action: (password: string) => Promise<void>, done: string) {
  const password = await askPassword(message)
  if (password !== null) {
    await run(() => action(password), done)
  }
}

async function register() {
  const id = form.id.trim()
  const key = form.key.trim() || undefined
  const ok = await run(async () => {
    credential.value = { machine: id, value: await api.addMachine(id, form.password, key) }
  }, t('machines.registeredNotice', { id }))
  if (ok) {
    registering.value = false
  }
}

function replaceToken(id: string) {
  return confirmed(t('machines.tokenConfirm', { id }), async (p) => {
    credential.value = { machine: id, value: await api.replaceToken(id, p) }
  }, t('machines.tokenIssued', { id }))
}

function remove(id: string) {
  return confirmed(t('machines.removeConfirm', { id }), (p) => api.removeMachine(id, p), t('machines.removed', { id }))
}

function addOwner(id: string, user: string) {
  return confirmed(t('machines.addOwnerConfirm', { user, id }), (p) => api.addOwner(id, user, p), t('machines.ownerAdded', { user, id }))
}

function removeOwner(id: string, user: string) {
  return confirmed(t('machines.removeOwnerConfirm', { user, id }), (p) => api.removeOwner(id, user, p), t('machines.ownerRemoved', { user, id }))
}

function command(id: string, action: string) {
  return action === 'token' ? replaceToken(id) : remove(id)
}

onMounted(load)
</script>

<template>
  <div class="page-head">
    <div>
      <h1 class="page-title">{{ t('machines.title') }}</h1>
      <p class="page-lead">{{ t('machines.lead') }}</p>
    </div>
    <!-- Registration, new tokens and removal are root actions, see docs/Review.md section 8.1. -->
    <el-button v-if="session?.role === 'root'" type="primary" @click="registering = true">
      <AppIcon name="plus" />
      <span>{{ t('machines.registerTitle') }}</span>
    </el-button>
  </div>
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

  <el-dialog v-model="registering" :title="t('machines.registerTitle')" width="32rem">
    <el-form label-position="top" @submit.prevent="register">
      <el-form-item :label="t('machines.id')">
        <el-input v-model="form.id" pattern="[a-z0-9\-]{1,32}" :placeholder="t('register.nameRule')" />
      </el-form-item>
      <el-form-item :label="t('machines.sshKey')">
        <el-input v-model="form.key" type="textarea" class="mono" :rows="3" spellcheck="false" :placeholder="t('machines.sshKeyPlaceholder')" />
      </el-form-item>
      <el-form-item :label="t('admin.password')" class="form-confirm">
        <el-input v-model="form.password" type="password" show-password autocomplete="current-password" />
      </el-form-item>
      <button type="submit" hidden />
    </el-form>
    <template #footer>
      <el-button @click="registering = false">{{ t('common.cancel') }}</el-button>
      <el-button type="primary" :loading="busy" :disabled="form.id.trim() === '' || form.password === ''" @click="register">{{ t('machines.register') }}</el-button>
    </template>
  </el-dialog>

  <section class="panel">
    <el-table :data="shownMachines" class="data-table">
      <el-table-column :label="t('common.machine')" min-width="120">
        <template #default="{ row }">
          <RouterLink :to="{ name: 'machine', params: { id: row.id } }" class="mono strong-link">{{ row.id }}</RouterLink>
        </template>
      </el-table-column>
      <el-table-column :label="t('common.state')" width="100">
        <template #default="{ row }">
          <span class="status" :class="row.online ? 'status-ok' : 'status-off'">{{ valueLabel('state', row.online ? 'online' : 'offline') }}</span>
        </template>
      </el-table-column>
      <el-table-column :label="t('machines.access')" width="160">
        <template #default="{ row }">
          <el-tag v-if="row.ssh" size="small" :type="sshTagType(row.ssh)">{{ valueLabel('ssh', row.ssh) }}</el-tag>
          <span v-else class="chip chip-muted">{{ t('machines.token') }}</span>
        </template>
      </el-table-column>
      <el-table-column :label="t('common.pendingReviews')" width="100">
        <template #default="{ row }">
          <span v-if="row.pending_reviews > 0" class="chip chip-warning">{{ row.pending_reviews }}</span>
          <span v-else class="muted">0</span>
        </template>
      </el-table-column>
      <el-table-column :label="t('machines.owners')" min-width="240">
        <template #default="{ row }">
          <div class="owner-list">
            <span v-for="owner in row.owners" :key="owner" class="chip">
              {{ owner }}
              <button
                type="button"
                class="chip-close"
                :disabled="busy"
                :aria-label="t('machines.removeOwner', { user: owner, id: row.id })"
                @click="removeOwner(row.id, owner)"
              >×</button>
            </span>
            <el-dropdown trigger="click" :disabled="busy" @command="(user: string) => addOwner(row.id, user)">
              <button type="button" class="chip chip-add" :aria-label="t('machines.addOwner')">
                <AppIcon name="plus" />
              </button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item v-for="name in userNames.filter((n) => !row.owners.includes(n))" :key="name" :command="name">{{ name }}</el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
          </div>
        </template>
      </el-table-column>
      <el-table-column :label="t('machines.registered')" width="200">
        <template #default="{ row }"><span class="muted">{{ formatTime(row.created_at) }}</span></template>
      </el-table-column>
      <el-table-column v-if="session?.role === 'root'" width="90" align="right" fixed="right">
        <template #default="{ row }">
          <el-dropdown trigger="click" :disabled="busy" @command="(c: string) => command(row.id, c)">
            <el-button size="small" text>{{ t('users.more') }}</el-button>
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item command="token">{{ t('machines.newToken') }}</el-dropdown-item>
                <el-dropdown-item command="remove" divided class="danger-item">{{ t('common.remove') }}</el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
        </template>
      </el-table-column>
    </el-table>
    <ListPager :total="machines.length" />
  </section>
  <p class="hint">{{ t('machines.sshHint') }}</p>
</template>
