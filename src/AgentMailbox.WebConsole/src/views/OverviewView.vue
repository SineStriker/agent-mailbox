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
  <h1 class="page-title">{{ t('overview.title') }}</h1>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon />
  <el-table v-else v-loading="loading" :data="machines" :empty-text="t('overview.empty')">
    <el-table-column :label="t('common.machine')">
      <template #default="{ row }">
        <RouterLink :to="{ name: 'machine', params: { id: row.id } }">{{ row.id }}</RouterLink>
      </template>
    </el-table-column>
    <el-table-column :label="t('common.state')">
      <template #default="{ row }">
        <el-tag :type="row.online ? 'success' : 'info'">{{ valueLabel('state', row.online ? 'online' : 'offline') }}</el-tag>
      </template>
    </el-table-column>
    <el-table-column :label="t('common.pendingReviews')">
      <template #default="{ row }">
        <RouterLink v-if="row.pending_reviews > 0" to="/console/review"><el-badge :value="row.pending_reviews" type="warning" /></RouterLink>
        <span v-else>0</span>
      </template>
    </el-table-column>
    <el-table-column>
      <template #default="{ row }">
        <RouterLink :to="{ name: 'policy', params: { machine: row.id } }">{{ t('overview.policy') }}</RouterLink>
      </template>
    </el-table-column>
  </el-table>
</template>
