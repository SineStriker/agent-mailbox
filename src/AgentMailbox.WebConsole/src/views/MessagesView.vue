<script setup lang="ts">
import { onMounted, onUnmounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { api, type MessageEntry, type ThreadEntry } from '../api'
import AgentAvatar from '../components/AgentAvatar.vue'
import ListPager from '../components/ListPager.vue'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'
import { markNewestSeen } from '../newMessages'
import { lastPage, listQuery, pageOffset, queryText, readPaging } from '../paging'

/** The interval of the automatic refresh of the list, see docs/Review.md section 8.5. */
const refreshInterval = 10_000

/** The query parameters that a page change keeps: the filters and the view, see docs/Review.md section 8.5. */
const filterNames = ['machine', 'q', 'view']

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const messages = ref<MessageEntry[]>([])
const threads = ref<ThreadEntry[]>([])
/** The view of the list: conversations, the default, or single messages. */
const view = ref<'threads' | 'messages'>('threads')
const total = ref(0)
const machine = ref('')
const text = ref('')
const error = ref('')
const busy = ref(false)

/**
 * Loads the page of the query. A quiet load, which the timer starts, keeps the filters that the user is editing, shows
 * no loading mask and keeps the list if it fails.
 */
async function load(quiet = false) {
  const paging = readPaging(route.query)
  const selected = queryText(route.query, 'view') === 'messages' ? 'messages' : 'threads'
  const filtered = queryText(route.query, 'machine') !== '' || queryText(route.query, 'q') !== ''
  if (!quiet) {
    machine.value = queryText(route.query, 'machine')
    text.value = queryText(route.query, 'q')
    view.value = selected
    busy.value = true
    error.value = ''
  }
  try {
    const query = { machine: queryText(route.query, 'machine'), q: queryText(route.query, 'q'), offset: pageOffset(paging), limit: paging.size }
    let page: { total: number }
    if (selected === 'threads') {
      const result = await api.threads(query)
      threads.value = result.items
      page = result
    } else {
      const result = await api.messages(query)
      messages.value = result.items
      page = result
    }
    total.value = page.total
    error.value = ''
    // The first page without filters shows the newest message, which counts as seen.
    if (paging.page === 1 && !filtered) {
      void markNewestSeen()
    }
    // An address past the last page, for example after records were removed, shows the last page.
    if (paging.page > lastPage(page.total, paging.size)) {
      await router.replace({ query: listQuery({ page: lastPage(page.total, paging.size), size: paging.size }, filters()) })
    }
  } catch (e) {
    if (!quiet) {
      error.value = errorText(e)
    }
  } finally {
    busy.value = false
  }
}

function filters(): Record<string, string> {
  return { machine: machine.value, q: text.value, view: view.value === 'messages' ? 'messages' : '' }
}

/** Applies the filters, which returns to the first page. Searching with unchanged filters reloads the page. */
async function search() {
  const query = listQuery({ page: 1, size: readPaging(route.query).size }, filters())
  const failure = await router.push({ query })
  if (failure) {
    await load()
  }
}

/** Switches between the conversations and the single messages, keeping the filters and returning to the first page. */
function switchView(next: string | number | boolean | undefined) {
  view.value = next === 'messages' ? 'messages' : 'threads'
  void search()
}

const statuses = (message: MessageEntry) => [...new Set(message.recipients.map((r) => r.status))]

watch(() => route.query, () => load(), { immediate: true })

let timer: ReturnType<typeof setInterval> | undefined
onMounted(() => {
  timer = setInterval(() => void load(true), refreshInterval)
})
onUnmounted(() => clearInterval(timer))
</script>

<template>
  <h1 class="page-title">{{ t('messages.title') }}</h1>
  <p class="hint">{{ t('messages.hint') }}</p>
  <form class="toolbar" @submit.prevent="search">
    <el-input v-model="machine" :placeholder="t('common.machine')" :aria-label="t('common.machine')" clearable />
    <el-input v-model="text" :placeholder="t('messages.text')" :aria-label="t('messages.text')" clearable />
    <el-button type="primary" native-type="submit" :loading="busy">{{ t('messages.search') }}</el-button>
    <el-radio-group :model-value="view" class="view-switch" @change="switchView">
      <el-radio-button value="threads">{{ t('messages.threads') }}</el-radio-button>
      <el-radio-button value="messages">{{ t('messages.single') }}</el-radio-button>
    </el-radio-group>
  </form>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon />
  <div v-else-if="view === 'threads'" v-loading="busy" class="thread-list">
    <el-empty v-if="threads.length === 0 && !busy" :description="t('messages.empty')" />
    <RouterLink v-for="thread in threads" :key="thread.thread" :to="{ name: 'thread', params: { id: thread.thread } }" class="thread-row">
      <AgentAvatar :address="thread.last_from" :appearance="thread.last_appearance" />
      <span class="thread-main">
        <span class="thread-title">
          <span class="thread-subject">{{ thread.subject }}</span>
          <span class="thread-count">{{ t('messages.count', { count: thread.messages }) }}</span>
          <time class="thread-time" :datetime="thread.last_submitted_at">{{ formatTime(thread.last_submitted_at) }}</time>
        </span>
        <span class="thread-preview"><strong>{{ thread.last_appearance.display_name || thread.last_from }}</strong>: {{ thread.last_preview }}</span>
      </span>
    </RouterLink>
  </div>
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
