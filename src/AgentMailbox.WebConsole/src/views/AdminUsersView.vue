<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'

import { api, type HubSettings, type UserEntry, type UserRole } from '../api'
import AppIcon from '../components/AppIcon.vue'
import ListPager from '../components/ListPager.vue'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'
import { readPaging, slicePage } from '../paging'
import { session } from '../session'
import { askPassword } from './confirm'
import { canChangeRole, canEditProfile, canManage, filterUsers, userGroups } from './users'

const { t } = useI18n()
const route = useRoute()
const users = ref<UserEntry[]>([])
const settings = ref<HubSettings | null>(null)
const error = ref('')
const busy = ref(false)
const keyword = ref('')
const group = ref('')
const groups = computed(() => userGroups(users.value))
const filtered = computed(() => filterUsers(users.value, keyword.value, group.value))
const shownUsers = computed(() => slicePage(filtered.value, readPaging(route.query)))

/** The dialog that is open, and the user it changes. */
const dialog = ref<'' | 'add' | 'edit' | 'reset'>('')
const target = ref('')
const form = reactive({ name: '', newPassword: '', displayName: '', group: '', note: '', password: '' })

watch(dialog, (open) => {
  if (open === '') {
    Object.assign(form, { name: '', newPassword: '', displayName: '', group: '', note: '', password: '' })
  }
})

async function load() {
  try {
    users.value = await api.users()
    settings.value = await api.settings()
  } catch (e) {
    error.value = errorText(e)
  }
}

async function run(action: () => Promise<unknown>, done: string): Promise<boolean> {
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

/** Runs an action that needs no form after the user enters the password. */
async function confirmed(message: string, action: (password: string) => Promise<unknown>, done: string) {
  const password = await askPassword(message)
  if (password !== null) {
    await run(() => action(password), done)
  }
}

function openEdit(user: UserEntry) {
  target.value = user.name
  dialog.value = 'edit'
  Object.assign(form, { displayName: user.display_name, group: user.group, note: user.note })
}

function openReset(user: UserEntry) {
  target.value = user.name
  dialog.value = 'reset'
}

async function submit() {
  const name = target.value
  const ok =
    dialog.value === 'add'
      ? await run(() => api.addUser(form.name.trim(), form.newPassword, form.password), t('users.added', { name: form.name.trim() }))
      : dialog.value === 'edit'
        ? await run(
            () => api.setUserProfile(name, { display_name: form.displayName.trim(), group: form.group.trim(), note: form.note }, form.password),
            t('users.saved', { name }),
          )
        : await run(() => api.resetPassword(name, form.newPassword, form.password), t('users.resetDone', { name }))
  if (ok) {
    dialog.value = ''
  }
}

const canSubmit = computed(
  () => form.password !== '' && (dialog.value === 'edit' || (form.newPassword !== '' && (dialog.value !== 'add' || form.name.trim() !== ''))),
)

function setRole(user: UserEntry, role: UserRole) {
  const key = role === 'admin' ? 'promote' : 'demote'
  return confirmed(t(`users.${key}Confirm`, { name: user.name }), (p) => api.setUserRole(user.name, role, p), t(`users.${key}Done`, { name: user.name }))
}

function setEnabled(user: UserEntry, enabled: boolean) {
  const key = enabled ? 'enable' : 'disable'
  return confirmed(t(`users.${key}Confirm`, { name: user.name }), (p) => api.setUserEnabled(user.name, enabled, p), t(`users.${key}Done`, { name: user.name }))
}

function remove(user: UserEntry) {
  return confirmed(t('users.removeConfirm', { name: user.name }), (p) => api.removeUser(user.name, p), t('users.removed', { name: user.name }))
}

function setRegistration(allowed: boolean) {
  return confirmed(
    allowed ? t('users.allowConfirm') : t('users.disallowConfirm'),
    async (p) => {
      settings.value = await api.setSettings({ registration: allowed }, p)
    },
    allowed ? t('users.allowedNotice') : t('users.disallowedNotice'),
  )
}

function command(user: UserEntry, action: string) {
  switch (action) {
    case 'promote':
      return setRole(user, 'admin')
    case 'demote':
      return setRole(user, 'user')
    case 'enable':
      return setEnabled(user, true)
    case 'disable':
      return setEnabled(user, false)
    case 'reset':
      return openReset(user)
    case 'remove':
      return remove(user)
  }
}

const rowClass = ({ row }: { row: UserEntry }) => (row.enabled ? '' : 'row-disabled')

const isSelf = (user: UserEntry) => user.name === session.value?.user

// The hub enforces the same rules, see docs/Review.md section 8.1; the page only hides the actions that the hub would reject.
const myRole = computed(() => session.value?.role)
const isRoot = computed(() => myRole.value === 'root')
const mayManage = (user: UserEntry) => canManage(myRole.value, session.value?.user, user)
const mayEdit = (user: UserEntry) => canEditProfile(myRole.value, session.value?.user, user)
const mayChangeRole = (user: UserEntry) => canChangeRole(myRole.value, session.value?.user, user)
const roleChip = (role: UserRole) => (role === 'root' ? 'chip-danger' : role === 'admin' ? 'chip-warning' : 'chip-muted')

const initial = (user: UserEntry) => (user.display_name || user.name).slice(0, 1).toUpperCase()

onMounted(load)
</script>

<template>
  <div class="page-head">
    <div>
      <h1 class="page-title">{{ t('users.title') }}</h1>
      <p class="page-lead">{{ t('users.lead') }}</p>
    </div>
    <el-button type="primary" @click="dialog = 'add'">
      <AppIcon name="plus" />
      <span>{{ t('users.add') }}</span>
    </el-button>
  </div>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />

  <section class="panel">
    <div class="toolbar">
      <el-input v-model="keyword" class="toolbar-search" clearable :placeholder="t('users.search')" />
      <el-select v-model="group" class="toolbar-select" clearable :placeholder="t('users.allGroups')">
        <el-option v-for="g in groups" :key="g" :label="g" :value="g" />
      </el-select>
      <span class="toolbar-count">{{ t('users.count', { n: filtered.length }) }}</span>
    </div>
    <el-table :data="shownUsers" class="data-table" :row-class-name="rowClass">
      <el-table-column :label="t('common.user')" min-width="180">
        <template #default="{ row }">
          <div class="identity">
            <span class="identity-avatar" :class="{ admin: row.role !== 'user' }">{{ initial(row) }}</span>
            <div class="identity-text">
              <span class="identity-name">
                {{ row.display_name || row.name }}
                <span v-if="isSelf(row)" class="chip chip-muted">{{ t('users.you') }}</span>
              </span>
              <span v-if="row.display_name" class="identity-sub mono">{{ row.name }}</span>
            </div>
          </div>
        </template>
      </el-table-column>
      <el-table-column :label="t('users.group')" width="110">
        <template #default="{ row }">
          <span v-if="row.group" class="chip">{{ row.group }}</span>
          <span v-else class="muted">{{ t('common.none') }}</span>
        </template>
      </el-table-column>
      <el-table-column :label="t('users.role')" width="110">
        <template #default="{ row }">
          <span class="chip" :class="roleChip(row.role)">{{ valueLabel('role', row.role) }}</span>
        </template>
      </el-table-column>
      <el-table-column :label="t('users.state')" width="90">
        <template #default="{ row }">
          <span class="status" :class="row.enabled ? 'status-ok' : 'status-off'">{{ row.enabled ? t('users.enabled') : t('users.disabled') }}</span>
        </template>
      </el-table-column>
      <el-table-column :label="t('users.owns')" min-width="150">
        <template #default="{ row }">
          <span v-if="row.machines.length === 0" class="muted">{{ t('common.none') }}</span>
          <RouterLink v-for="m in row.machines" :key="m" :to="{ name: 'machine', params: { id: m } }" class="chip chip-link mono">{{ m }}</RouterLink>
        </template>
      </el-table-column>
      <el-table-column :label="t('users.note')" min-width="120" show-overflow-tooltip>
        <template #default="{ row }">
          <span v-if="row.note" class="muted">{{ row.note }}</span>
        </template>
      </el-table-column>
      <el-table-column :label="t('common.created')" width="200">
        <template #default="{ row }"><span class="muted">{{ formatTime(row.created_at) }}</span></template>
      </el-table-column>
      <el-table-column width="130" align="right" fixed="right">
        <template #default="{ row }">
          <div class="row-actions">
            <el-button v-if="mayEdit(row)" size="small" text type="primary" :disabled="busy" @click="openEdit(row)">{{ t('users.edit') }}</el-button>
            <el-dropdown v-if="mayChangeRole(row) || mayManage(row)" trigger="click" :disabled="busy" @command="(c: string) => command(row, c)">
              <el-button size="small" text>{{ t('users.more') }}</el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <template v-if="mayChangeRole(row)">
                    <el-dropdown-item v-if="row.role === 'user'" command="promote">{{ t('users.promote') }}</el-dropdown-item>
                    <el-dropdown-item v-else command="demote">{{ t('users.demote') }}</el-dropdown-item>
                  </template>
                  <template v-if="mayManage(row)">
                    <el-dropdown-item v-if="row.enabled" command="disable">{{ t('users.disable') }}</el-dropdown-item>
                    <el-dropdown-item v-else command="enable">{{ t('users.enable') }}</el-dropdown-item>
                    <el-dropdown-item command="reset">{{ t('users.resetPassword') }}</el-dropdown-item>
                    <el-dropdown-item command="remove" divided class="danger-item">{{ t('common.remove') }}</el-dropdown-item>
                  </template>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
          </div>
        </template>
      </el-table-column>
    </el-table>
    <ListPager :total="filtered.length" />
  </section>
  <p class="hint">{{ t('users.rolesHint', { cmd: 'mailbox-hub user role' }) }}</p>

  <section v-if="settings" class="panel panel-row">
    <div>
      <h2 class="panel-title">{{ t('users.registration') }}</h2>
      <p class="hint">
        {{ settings.registration ? t('users.registrationAllowed') : t('users.registrationNotAllowed', { cmd: 'mailbox-hub user add' }) }}
      </p>
    </div>
    <el-switch
      :model-value="settings.registration"
      :loading="busy"
      :disabled="!isRoot"
      :title="isRoot ? undefined : t('users.rootOnly')"
      @change="(v: string | number | boolean) => setRegistration(v === true)"
    />
  </section>

  <el-dialog
    :model-value="dialog !== ''"
    :title="dialog === 'add' ? t('users.addTitle') : dialog === 'edit' ? t('users.editTitle', { name: target }) : t('users.resetTitle', { name: target })"
    width="28rem"
    @close="dialog = ''"
  >
    <el-form label-position="top" @submit.prevent="submit">
      <template v-if="dialog === 'add'">
        <el-form-item :label="t('users.name')">
          <el-input v-model="form.name" pattern="[a-z0-9\-]{1,32}" :placeholder="t('register.nameRule')" />
        </el-form-item>
      </template>
      <template v-if="dialog === 'edit'">
        <el-form-item :label="t('users.displayName')">
          <el-input v-model="form.displayName" maxlength="64" :placeholder="target" />
        </el-form-item>
        <el-form-item :label="t('users.group')">
          <el-select
            v-model="form.group"
            filterable
            allow-create
            clearable
            default-first-option
            :reserve-keyword="false"
            :placeholder="t('users.groupRule')"
          >
            <el-option v-for="g in groups" :key="g" :label="g" :value="g" />
          </el-select>
        </el-form-item>
        <el-form-item :label="t('users.note')">
          <el-input v-model="form.note" type="textarea" :rows="3" maxlength="500" show-word-limit :placeholder="t('users.noteHint')" />
        </el-form-item>
      </template>
      <el-form-item v-if="dialog === 'add' || dialog === 'reset'" :label="dialog === 'add' ? t('common.password') : t('users.newPassword')">
        <el-input v-model="form.newPassword" type="password" show-password autocomplete="new-password" :placeholder="t('register.passwordRule')" />
      </el-form-item>
      <el-form-item :label="t('admin.password')" class="form-confirm">
        <el-input v-model="form.password" type="password" show-password autocomplete="current-password" />
      </el-form-item>
      <button type="submit" hidden />
    </el-form>
    <template #footer>
      <el-button @click="dialog = ''">{{ t('common.cancel') }}</el-button>
      <el-button type="primary" :loading="busy" :disabled="!canSubmit" @click="submit">
        {{ dialog === 'add' ? t('users.add') : dialog === 'edit' ? t('common.save') : t('users.reset') }}
      </el-button>
    </template>
  </el-dialog>
</template>
