<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type AuditEntry } from '../api'
import { errorText, formatTime } from '../format'

const { t } = useI18n()
const entries = ref<AuditEntry[]>([])
const machine = ref('')
const agent = ref('')
const operation = ref('')
const error = ref('')
const busy = ref(false)
const more = ref(false)
const pageSize = 100

async function load(append: boolean) {
  busy.value = true
  error.value = ''
  try {
    const before = append ? entries.value.at(-1)?.id : undefined
    const page = await api.audit({ machine: machine.value.trim(), agent: agent.value.trim(), operation: operation.value.trim(), before, limit: pageSize })
    entries.value = append ? [...entries.value, ...page] : page
    more.value = page.length === pageSize
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}

onMounted(() => load(false))
</script>

<template>
  <h1 class="page-title">{{ t('audit.title') }}</h1>
  <p class="hint">{{ t('audit.hint') }}</p>
  <form class="toolbar" @submit.prevent="load(false)">
    <el-input v-model="machine" :placeholder="t('common.machine')" :aria-label="t('common.machine')" clearable />
    <el-input v-model="agent" :placeholder="t('common.agent')" :aria-label="t('common.agent')" clearable />
    <el-input v-model="operation" :placeholder="t('audit.operationFilter')" :aria-label="t('audit.operation')" clearable />
    <el-button type="primary" native-type="submit" :loading="busy">{{ t('audit.filter') }}</el-button>
  </form>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon />
  <el-table v-else v-loading="busy" :data="entries" :empty-text="t('audit.empty')">
    <el-table-column :label="t('audit.time')" width="190">
      <template #default="{ row }">{{ formatTime(row.at) }}</template>
    </el-table-column>
    <el-table-column :label="t('common.agent')">
      <template #default="{ row }">{{ row.agent }}@{{ row.source }}</template>
    </el-table-column>
    <el-table-column prop="target" :label="t('audit.target')" />
    <el-table-column prop="operation" :label="t('audit.operation')" />
    <el-table-column :label="t('audit.path')" min-width="220">
      <template #default="{ row }">
        <span class="mono">{{ row.root }}/{{ row.path }}<template v-if="row.destination"> → {{ row.destination }}</template></span>
      </template>
    </el-table-column>
    <el-table-column :label="t('audit.result')">
      <template #default="{ row }">
        <el-tag size="small" :type="row.result === 'ok' ? 'success' : 'danger'">{{ row.result }}</el-tag>
      </template>
    </el-table-column>
  </el-table>
  <div v-if="more" class="actions">
    <el-button :loading="busy" @click="load(true)">{{ t('audit.older') }}</el-button>
  </div>
</template>
