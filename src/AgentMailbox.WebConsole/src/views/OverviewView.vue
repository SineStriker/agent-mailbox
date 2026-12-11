<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type MachineInfo } from '../api'
import { errorText } from '../format'
import { valueLabel } from '../i18n'

const { t } = useI18n()
const machines = ref<MachineInfo[]>([])
const error = ref('')
const loading = ref(true)

onMounted(async () => {
  try {
    machines.value = await api.machines()
  } catch (e) {
    error.value = errorText(e)
  } finally {
    loading.value = false
  }
})
</script>

<template>
  <div class="page-head">
    <div>
      <h1 class="page-title">{{ t('overview.title') }}</h1>
      <p class="page-lead">{{ t('overview.lead') }}</p>
    </div>
  </div>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon />
  <el-table v-else v-loading="loading" :data="machines" :empty-text="t('overview.empty')">
    <el-table-column :label="t('common.machine')" min-width="140">
      <template #default="{ row }">
        <RouterLink :to="{ name: 'machine', params: { id: row.id } }" class="mono strong-link">{{ row.id }}</RouterLink>
      </template>
    </el-table-column>
    <el-table-column :label="t('common.state')" width="120">
      <template #default="{ row }">
        <span class="status" :class="row.online ? 'status-ok' : 'status-off'">{{ valueLabel('state', row.online ? 'online' : 'offline') }}</span>
      </template>
    </el-table-column>
    <el-table-column :label="t('common.pendingReviews')" width="120">
      <template #default="{ row }">
        <RouterLink v-if="row.pending_reviews > 0" :to="{ name: 'review' }" class="chip chip-warning chip-link">{{ row.pending_reviews }}</RouterLink>
        <span v-else class="muted">0</span>
      </template>
    </el-table-column>
    <el-table-column width="220" align="right">
      <template #default="{ row }">
        <div class="row-actions">
          <RouterLink :to="{ name: 'machine', params: { id: row.id }, query: { tab: 'policy' } }">
            <el-button size="small" text type="primary">{{ t('overview.policy') }}</el-button>
          </RouterLink>
          <RouterLink :to="{ name: 'machine', params: { id: row.id }, query: { tab: 'visibility' } }">
            <el-button size="small" text>{{ t('machine.visibility') }}</el-button>
          </RouterLink>
        </div>
      </template>
    </el-table-column>
  </el-table>
</template>
