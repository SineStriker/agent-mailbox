<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { api, type MessageEntry } from '../api'
import ListPager from '../components/ListPager.vue'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'
import { lastPage, listQuery, pageOffset, queryText, readPaging } from '../paging'

const filterNames = ['machine', 'q']

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const messages = ref<MessageEntry[]>([])
const total = ref(0)
const machine = ref('')
const text = ref('')
const error = ref('')
const busy = ref(false)

async function load() {
  const paging = readPaging(route.query)
  machine.value = queryText(route.query, 'machine')
  text.value = queryText(route.query, 'q')
  busy.value = true
  error.value = ''
  try {
    const page = await api.messages({ machine: machine.value, q: text.value, offset: pageOffset(paging), limit: paging.size })
    messages.value = page.items
    total.value = page.total
    // An address past the last page, for example after records were removed, shows the last page.
    if (paging.page > lastPage(page.total, paging.size)) {
      await router.replace({ query: listQuery({ page: lastPage(page.total, paging.size), size: paging.size }, { machine: machine.value, q: text.value }) })
    }
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}

/** Applies the filters, which returns to the first page. Searching with unchanged filters reloads the page. */
async function search() {
  const query = listQuery({ page: 1, size: readPaging(route.query).size }, { machine: machine.value, q: text.value })
  const failure = await router.push({ query })
  if (failure) {
    await load()
  }
}

const statuses = (message: MessageEntry) => [...new Set(message.recipients.map((r) => r.status))]

watch(() => route.query, load, { immediate: true })
</script>

<template>
  <h1 class="page-title">{{ t('messages.title') }}</h1>
  <p class="hint">{{ t('messages.hint') }}</p>
  <form class="toolbar" @submit.prevent="search">
    <el-input v-model="machine" :placeholder="t('common.machine')" :aria-label="t('common.machine')" clearable />
    <el-input v-model="text" :placeholder="t('messages.text')" :aria-label="t('messages.text')" clearable />
    <el-button type="primary" native-type="submit" :loading="busy">{{ t('messages.search') }}</el-button>
  </form>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon />
  <el-table v-else v-loading="busy" :data="messages" :empty-text="t('messages.empty')">
    <el-table-column :label="t('common.submitted')" width="190">
      <template #default="{ row }">{{ formatTime(row.submitted_at) }}</template>
    </el-table-column>
    <el-table-column prop="from" :label="t('common.from')" />
    <el-table-column :label="t('common.to')">
      <template #default="{ row }">{{ [...row.to, ...(row.cc ?? [])].join(', ') }}</template>
    </el-table-column>
    <el-table-column :label="t('common.kind')" width="100">
      <template #default="{ row }"><el-tag size="small">{{ valueLabel('kind', row.kind) }}</el-tag></template>
    </el-table-column>
    <el-table-column :label="t('common.subject')" min-width="200">
      <template #default="{ row }">
        <RouterLink :to="{ name: 'message', params: { id: row.id } }">{{ row.subject }}</RouterLink>
      </template>
    </el-table-column>
    <el-table-column :label="t('common.status')">
      <template #default="{ row }">{{ statuses(row).map((s) => valueLabel('status', s)).join(', ') }}</template>
    </el-table-column>
  </el-table>
  <ListPager v-if="!error" :total="total" :filters="filterNames" />
</template>
