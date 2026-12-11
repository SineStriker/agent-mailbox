<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { api, type AuditEntry } from '../api'
import ListPager from '../components/ListPager.vue'
import { errorText, formatTime } from '../format'
import { lastPage, listQuery, pageOffset, queryText, readPaging } from '../paging'

const filterNames = ['machine', 'agent', 'operation']

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const entries = ref<AuditEntry[]>([])
const total = ref(0)
const machine = ref('')
const agent = ref('')
const operation = ref('')
const error = ref('')
const busy = ref(false)

async function load() {
  const paging = readPaging(route.query)
  machine.value = queryText(route.query, 'machine')
  agent.value = queryText(route.query, 'agent')
  operation.value = queryText(route.query, 'operation')
  busy.value = true
  error.value = ''
  try {
    const page = await api.audit({ machine: machine.value, agent: agent.value, operation: operation.value, offset: pageOffset(paging), limit: paging.size })
    entries.value = page.items
    total.value = page.total
    // An address past the last page, for example after records were removed, shows the last page.
    if (paging.page > lastPage(page.total, paging.size)) {
      await router.replace({ query: listQuery({ page: lastPage(page.total, paging.size), size: paging.size }, { machine: machine.value, agent: agent.value, operation: operation.value }) })
    }
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}

/** Applies the filters, which returns to the first page. Filtering with unchanged filters reloads the page. */
async function filter() {
  const query = listQuery({ page: 1, size: readPaging(route.query).size }, { machine: machine.value, agent: agent.value, operation: operation.value })
  const failure = await router.push({ query })
  if (failure) {
    await load()
  }
}

watch(() => route.query, load, { immediate: true })
</script>

<template>
  <h1 class="page-title">{{ t('audit.title') }}</h1>
  <p class="hint">{{ t('audit.hint') }}</p>
  <form class="toolbar" @submit.prevent="filter">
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
  <ListPager v-if="!error" :total="total" :filters="filterNames" />
</template>
