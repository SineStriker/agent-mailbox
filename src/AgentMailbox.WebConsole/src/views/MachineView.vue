<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { api, type MachineDetails } from '../api'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'
import { queryText } from '../paging'
import { session } from '../session'
import MachinePolicy from './MachinePolicy.vue'
import { machineTab, viewerChoices, type MachineTab } from './machine'

const props = defineProps<{ id: string }>()

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const details = ref<MachineDetails | null>(null)
const viewers = ref<string[]>([])
const known = ref<string[]>([])
const error = ref('')
const busy = ref(false)

/** The tab of the query parameter tab. Only owners see the policy tab, see docs/Review.md section 8.2. */
const tab = computed<MachineTab>(() => machineTab(queryText(route.query, 'tab'), details.value?.owner ?? false))
const choices = computed(() => viewerChoices(props.id, known.value, viewers.value))
const viewersChanged = computed(() => details.value !== null && viewers.value.join(',') !== details.value.viewers.join(','))

function selectTab(name: string | number) {
  void router.replace({ query: name === 'profile' ? {} : { tab: String(name) } })
}

async function load() {
  try {
    details.value = await api.machineDetails(props.id)
    viewers.value = [...details.value.viewers]
  } catch (e) {
    error.value = errorText(e)
  }
  try {
    // The machine list only offers choices; any machine identifier can still be typed.
    known.value = session.value?.admin ? (await api.allMachines()).map((m) => m.id) : (await api.machines()).map((m) => m.id)
  } catch {
    known.value = []
  }
}

async function saveViewers() {
  busy.value = true
  try {
    const saved = await api.setViewers(props.id, viewers.value)
    viewers.value = [...saved]
    if (details.value) {
      details.value.viewers = saved
    }
    ElMessage.success(saved.length === 0 ? t('machine.noViewers') : t('machine.viewersSaved', { list: saved.join(', ') }))
  } catch (e) {
    ElMessage.error(errorText(e))
  } finally {
    busy.value = false
  }
}

onMounted(load)
</script>

<template>
  <el-breadcrumb separator="/" class="crumbs">
    <el-breadcrumb-item :to="{ name: 'overview' }">{{ t('nav.overview') }}</el-breadcrumb-item>
    <el-breadcrumb-item>{{ id }}</el-breadcrumb-item>
  </el-breadcrumb>
  <div class="page-head">
    <div>
      <h1 class="page-title">
        <span class="mono">{{ id }}</span>
        <span v-if="details" class="status" :class="details.online ? 'status-ok' : 'status-off'">
          {{ valueLabel('state', details.online ? 'online' : 'offline') }}
        </span>
      </h1>
      <p v-if="details" class="page-lead">
        <template v-if="details.daemon_version">{{ t('machine.daemon') }} <span class="mono">{{ details.daemon_version }}</span> · {{ details.os }} · </template>
        {{ t('machine.reported') }} {{ details.reported_at ? formatTime(details.reported_at) : t('common.never') }}
      </p>
    </div>
  </div>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />

  <el-tabs v-if="details" :model-value="tab" class="page-tabs" @tab-change="selectTab">
    <el-tab-pane :label="t('machine.profile')" name="profile">
      <section class="panel">
        <header class="panel-header">
          <h2 class="panel-title">{{ t('machine.agents') }}</h2>
          <span class="hint">{{ t('machine.agentsHint', { cmd: 'mailbox agent set' }) }}</span>
        </header>
        <el-table :data="details.agents" class="data-table" :empty-text="t('machine.noAgents')">
          <el-table-column :label="t('common.agent')" min-width="140">
            <template #default="{ row }"><span class="mono">{{ row.name }}@{{ details.id }}</span></template>
          </el-table-column>
          <el-table-column :label="t('machine.harness')" min-width="120">
            <template #default="{ row }">
              <template v-if="row.harness">{{ row.harness }} <span class="muted">{{ row.harness_version ?? '' }}</span></template>
              <span v-else class="muted">{{ t('common.none') }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('machine.model')" min-width="120">
            <template #default="{ row }">
              <span v-if="row.model" class="chip mono">{{ row.model }}</span>
              <span v-else class="muted">{{ t('common.none') }}</span>
            </template>
          </el-table-column>
          <el-table-column prop="description" :label="t('machine.description')" min-width="200" show-overflow-tooltip />
          <el-table-column :label="t('machine.wake')" width="100">
            <template #default="{ row }">
              <span v-if="row.wake" class="status status-ok">{{ t('machine.wakeRegistered') }}</span>
              <span v-else class="muted">{{ t('common.none') }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('machine.lastActive')" width="200">
            <template #default="{ row }"><span class="muted">{{ row.last_active ? formatTime(row.last_active) : t('common.none') }}</span></template>
          </el-table-column>
        </el-table>
      </section>

      <section class="panel">
        <header class="panel-header">
          <h2 class="panel-title">{{ t('machine.roots') }}</h2>
          <span class="hint">{{ t('machine.rootsHint', { id: details.id }) }}</span>
        </header>
        <el-table :data="details.roots" class="data-table" :empty-text="t('machine.noRoots')">
          <el-table-column :label="t('machine.root')" min-width="140">
            <template #default="{ row }"><span class="mono">{{ details.id }}:{{ row.name }}</span></template>
          </el-table-column>
          <el-table-column :label="t('machine.read')" min-width="140">
            <template #default="{ row }">
              <span v-for="p in row.read" :key="p" class="chip mono">{{ p }}</span>
              <span v-if="row.read.length === 0" class="muted">{{ t('common.none') }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('machine.write')" min-width="140">
            <template #default="{ row }">
              <span v-for="p in row.write" :key="p" class="chip mono">{{ p }}</span>
              <span v-if="row.write.length === 0" class="muted">{{ t('common.none') }}</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('machine.delete')" width="100">
            <template #default="{ row }">
              <span v-if="row.allow_remove" class="status status-warn">{{ t('machine.deleteAllowed') }}</span>
              <span v-else class="muted">{{ t('common.none') }}</span>
            </template>
          </el-table-column>
        </el-table>
      </section>
    </el-tab-pane>

    <el-tab-pane v-if="details.owner" :label="t('machine.policy')" name="policy" lazy>
      <MachinePolicy :machine="id" />
    </el-tab-pane>

    <el-tab-pane :label="t('machine.visibility')" name="visibility">
      <section class="panel">
        <p class="hint">{{ t('machine.visibilityHint', { id: details.id, cmd: 'mailbox agents' }) }}</p>
        <el-form v-if="details.owner" label-position="top" @submit.prevent="saveViewers">
          <el-form-item :label="t('machine.viewers', { id: details.id })">
            <el-select
              v-model="viewers"
              multiple
              filterable
              allow-create
              default-first-option
              :reserve-keyword="false"
              class="viewer-select"
              :placeholder="t('machine.viewersPlaceholder')"
              :no-data-text="t('machine.viewersPlaceholder')"
            >
              <el-option v-for="m in choices" :key="m" :label="m" :value="m" />
            </el-select>
          </el-form-item>
          <div class="form-actions">
            <el-button type="primary" native-type="submit" :loading="busy" :disabled="!viewersChanged">{{ t('common.save') }}</el-button>
            <el-button :disabled="busy || !viewersChanged" @click="viewers = [...details.viewers]">{{ t('policy.discard') }}</el-button>
          </div>
        </el-form>
        <template v-else>
          <div class="chip-list">
            <span v-for="m in details.viewers" :key="m" class="chip mono">{{ m }}</span>
            <span v-if="details.viewers.length === 0" class="muted">{{ t('common.none') }}</span>
          </div>
          <p class="hint">{{ t('machine.ownersOnly', { id: details.id }) }}</p>
        </template>
      </section>
    </el-tab-pane>
  </el-tabs>
</template>
