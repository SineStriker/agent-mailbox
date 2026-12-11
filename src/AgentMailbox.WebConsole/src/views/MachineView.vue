<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type MachineDetails } from '../api'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'

const props = defineProps<{ id: string }>()

const { t } = useI18n()
const details = ref<MachineDetails | null>(null)
const viewers = ref('')
const error = ref('')
const busy = ref(false)

async function load() {
  try {
    details.value = await api.machineDetails(props.id)
    viewers.value = details.value.viewers.join(', ')
  } catch (e) {
    error.value = errorText(e)
  }
}

async function save() {
  busy.value = true
  error.value = ''
  try {
    const list = viewers.value.split(/[\s,]+/).filter((v) => v !== '')
    const saved = await api.setViewers(props.id, list)
    viewers.value = saved.join(', ')
    ElMessage.success(saved.length === 0 ? t('machine.noViewers') : t('machine.viewersSaved', { list: saved.join(', ') }))
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}

const list = (machines: string[]) => (machines.length === 0 ? t('common.none') : machines.join(', '))

onMounted(load)
</script>

<template>
  <h1 class="page-title">{{ t('machine.title', { id }) }}</h1>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />
  <template v-if="details">
    <el-descriptions :column="3" border size="small">
      <el-descriptions-item :label="t('common.state')">
        <el-tag :type="details.online ? 'success' : 'info'">{{ valueLabel('state', details.online ? 'online' : 'offline') }}</el-tag>
      </el-descriptions-item>
      <el-descriptions-item :label="t('machine.reported')">{{ details.reported_at ? formatTime(details.reported_at) : t('common.never') }}</el-descriptions-item>
      <el-descriptions-item :label="t('machine.daemon')">
        <template v-if="details.daemon_version">{{ details.daemon_version }} ({{ details.os }})</template>
        <template v-else>{{ t('common.none') }}</template>
      </el-descriptions-item>
    </el-descriptions>

    <h2 class="section-title">{{ t('machine.agents') }}</h2>
    <p class="hint">{{ t('machine.agentsHint', { cmd: 'mailbox agent set' }) }}</p>
    <el-table :data="details.agents" :empty-text="t('machine.noAgents')">
      <el-table-column :label="t('common.agent')">
        <template #default="{ row }">{{ row.name }}@{{ details.id }}</template>
      </el-table-column>
      <el-table-column :label="t('machine.harness')">
        <template #default="{ row }">{{ row.harness ?? t('common.none') }} {{ row.harness_version ?? '' }}</template>
      </el-table-column>
      <el-table-column :label="t('machine.model')">
        <template #default="{ row }">{{ row.model ?? t('common.none') }}</template>
      </el-table-column>
      <el-table-column prop="description" :label="t('machine.description')" min-width="200" />
      <el-table-column :label="t('machine.wake')" width="100">
        <template #default="{ row }">{{ row.wake ? t('machine.wakeRegistered') : t('common.none') }}</template>
      </el-table-column>
      <el-table-column :label="t('machine.lastActive')" width="190">
        <template #default="{ row }">{{ row.last_active ? formatTime(row.last_active) : t('common.none') }}</template>
      </el-table-column>
    </el-table>

    <h2 class="section-title">{{ t('machine.roots') }}</h2>
    <p class="hint">{{ t('machine.rootsHint', { id: details.id }) }}</p>
    <el-table :data="details.roots" :empty-text="t('machine.noRoots')">
      <el-table-column :label="t('machine.root')">
        <template #default="{ row }"><span class="mono">{{ details.id }}:{{ row.name }}</span></template>
      </el-table-column>
      <el-table-column :label="t('machine.read')">
        <template #default="{ row }">{{ list(row.read) }}</template>
      </el-table-column>
      <el-table-column :label="t('machine.write')">
        <template #default="{ row }">{{ list(row.write) }}</template>
      </el-table-column>
      <el-table-column :label="t('machine.delete')" width="100">
        <template #default="{ row }">{{ row.allow_remove ? t('machine.deleteAllowed') : t('common.none') }}</template>
      </el-table-column>
    </el-table>

    <h2 class="section-title">{{ t('machine.visibility') }}</h2>
    <p class="hint">{{ t('machine.visibilityHint', { id: details.id, cmd: 'mailbox agents' }) }}</p>
    <el-card v-if="details.owner" shadow="never">
      <el-form label-position="top" @submit.prevent="save">
        <el-form-item :label="t('machine.viewers', { id: details.id })">
          <el-input v-model="viewers" class="mono" placeholder="ws1, lab3" />
        </el-form-item>
        <el-button type="primary" native-type="submit" :loading="busy">{{ t('common.save') }}</el-button>
      </el-form>
    </el-card>
    <p v-else>{{ list(details.viewers) }} <span class="secondary">{{ t('machine.ownersOnly', { id: details.id }) }}</span></p>
  </template>
</template>
