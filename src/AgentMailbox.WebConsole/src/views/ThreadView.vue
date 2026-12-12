<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { api, type MessageEntry, type ThreadView } from '../api'
import AgentAvatar from '../components/AgentAvatar.vue'
import AgentName from '../components/AgentName.vue'
import { arrange } from '../conversation'
import { errorText, formatTime, recipients } from '../format'
import { valueLabel } from '../i18n'
import { renderMarkdown } from '../markdown'
import { queryText } from '../paging'
import { defaultThreadPageSize, lastThreadPage, pageAt, readThreadPaging, threadPageSizes, threadQuery } from '../threadPaging'

const props = defineProps<{ id: string }>()

/** The interval of the automatic refresh, see docs/Review.md section 8.5. */
const refreshInterval = 10_000

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const view = ref<ThreadView | null>(null)
const error = ref('')
let timer: ReturnType<typeof setInterval> | undefined

const size = computed(() => readThreadPaging(route.query).size)
const page = computed(() => (view.value ? pageAt(view.value.offset, size.value) : 1))
const last = computed(() => (view.value ? lastThreadPage(view.value.total, size.value) : 1))

const items = computed(() => (view.value ? arrange(view.value.messages, view.value.previous, view.value.originals) : []))

/** The HTML of each body, rendered once per loaded version of the page. */
const bodies = computed(() => new Map((view.value?.messages ?? []).map((message) => [message.id, renderMarkdown(message.body ?? '')])))

const appearance = (address: string) => view.value?.appearances[address]

function nearBottom(): boolean {
  const element = document.scrollingElement
  return element === null || element.scrollHeight - element.scrollTop - element.clientHeight < 80
}

/**
 * The query that the page last wrote itself. Writing the page number of a page loaded without one, or by a message,
 * changes the query without a new page, therefore the watcher skips this query.
 */
let written = ''
const routeKey = () => JSON.stringify([route.query.page, route.query.size, route.query.at])

/** Loads the page of the query and scrolls to the newest message, the requested message, or the top. */
async function open() {
  const paging = readThreadPaging(route.query)
  const at = queryText(route.query, 'at')
  try {
    view.value = await api.thread(props.id, {
      limit: paging.size,
      ...(at !== '' ? { at } : paging.page !== null ? { offset: (paging.page - 1) * paging.size } : {}),
    })
    error.value = ''
  } catch (e) {
    error.value = errorText(e)
    return
  }
  if (at !== '' || paging.page === null) {
    await router.replace({ query: threadQuery(page.value, paging.size) })
    written = routeKey()
  }
  await nextTick()
  if (at !== '') {
    flash(at)
  } else if (page.value === last.value) {
    window.scrollTo({ top: document.documentElement.scrollHeight })
  } else {
    window.scrollTo({ top: 0 })
  }
}

/**
 * Reloads the current page to update the statuses. On the last page, new messages beyond the page lead to the new last
 * page if the newest message was in view, as in instant messengers.
 */
async function refresh() {
  if (view.value === null) {
    return
  }
  const follow = page.value === last.value && nearBottom()
  const known = view.value.messages.at(-1)?.id
  let next: ThreadView
  try {
    next = await api.thread(props.id, { offset: view.value.offset, limit: size.value })
  } catch {
    // The next refresh retries; the error of a failed refresh would hide the loaded page.
    return
  }
  view.value = next
  if (!follow) {
    return
  }
  if (lastThreadPage(next.total, size.value) > page.value) {
    await router.replace({ query: threadQuery(lastThreadPage(next.total, size.value), size.value) })
  } else if (next.messages.at(-1)?.id !== known) {
    await nextTick()
    window.scrollTo({ top: document.documentElement.scrollHeight })
  }
}

function flash(id: string) {
  const element = document.getElementById(`m-${id}`)
  element?.scrollIntoView({ block: 'center' })
  element?.classList.add('flash')
  setTimeout(() => element?.classList.remove('flash'), 1500)
}

/** Scrolls to a quoted original on this page, or opens the page that contains it. */
function showOriginal(message: MessageEntry, onPage: boolean) {
  if (onPage) {
    flash(message.id)
  } else {
    void router.push({ query: { at: message.id, ...(size.value === defaultThreadPageSize ? {} : { size: String(size.value) }) } })
  }
}

function go(target: number, targetSize: number) {
  void router.push({ query: threadQuery(target, targetSize) })
}

watch(routeKey, (key) => {
  if (key !== written) {
    void open()
  }
})

onMounted(async () => {
  await open()
  timer = setInterval(() => void refresh(), refreshInterval)
})

onUnmounted(() => clearInterval(timer))
</script>

<template>
  <el-breadcrumb separator="/" class="crumbs">
    <el-breadcrumb-item :to="{ name: 'messages' }">{{ t('message.back') }}</el-breadcrumb-item>
    <el-breadcrumb-item v-if="view">{{ view.subject }}</el-breadcrumb-item>
  </el-breadcrumb>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />
  <template v-if="view">
    <h1 class="page-title">{{ view.subject }}</h1>
    <p v-if="view.hidden > 0" class="hint">{{ t('thread.hidden', { count: view.hidden }) }}</p>
    <div v-if="last > 1" class="list-pager thread-pager">
      <el-pagination
        background
        layout="total, sizes, prev, pager, next, jumper"
        :total="view.total"
        :current-page="page"
        :page-size="size"
        :page-sizes="[...threadPageSizes]"
        @current-change="(target: number) => go(target, size)"
        @size-change="(target: number) => go(1, target)"
      />
    </div>
    <div class="chat">
      <article
        v-for="item in items"
        :id="`m-${item.message.id}`"
        :key="item.message.id"
        class="chat-message"
        :class="{ continued: item.continued }"
      >
        <div class="chat-gutter">
          <AgentAvatar v-if="!item.continued" :address="item.message.from" :appearance="appearance(item.message.from)" />
          <time v-else class="chat-time-hover" :datetime="item.message.submitted_at" :title="formatTime(item.message.submitted_at)">
            {{ formatTime(item.message.submitted_at).slice(11, 16) }}
          </time>
        </div>
        <div class="chat-main">
          <button
            v-if="item.quote?.kind === 'shown'"
            type="button"
            class="chat-quote"
            @click="showOriginal(item.quote.message, item.quote.onPage)"
          >
            <AgentAvatar :address="item.quote.message.from" :appearance="appearance(item.quote.message.from)" size="small" />
            <span class="chat-quote-from">{{ appearance(item.quote.message.from)?.display_name || item.quote.message.from }}</span>
            <span class="chat-quote-text">{{ item.quote.firstLine || item.quote.message.subject }}</span>
          </button>
          <div v-else-if="item.quote?.kind === 'missing'" class="chat-quote missing">{{ t('thread.missingOriginal') }}</div>
          <header v-if="!item.continued" class="chat-header">
            <AgentName class="chat-from" :address="item.message.from" :appearance="appearance(item.message.from)" />
            <el-tag v-if="item.message.from === view.starter" size="small" effect="plain" round>{{ t('thread.starter') }}</el-tag>
            <el-tag v-if="item.message.kind !== 'message'" size="small" type="info">{{ valueLabel('kind', item.message.kind) }}</el-tag>
            <time class="chat-time" :datetime="item.message.submitted_at">{{ formatTime(item.message.submitted_at) }}</time>
            <span class="chat-to">→ {{ recipients(item.message).join(', ') }}</span>
          </header>
          <!-- renderMarkdown escapes raw HTML and allows only http and https links, see markdown.ts. -->
          <!-- eslint-disable-next-line vue/no-v-html -->
          <div class="chat-body markdown" v-html="bodies.get(item.message.id)" />
          <div v-if="item.statuses.length > 0" class="chat-footer">
            <el-tag v-for="status in item.statuses" :key="status" size="small" type="warning">{{ valueLabel('status', status) }}</el-tag>
          </div>
        </div>
        <RouterLink :to="{ name: 'message', params: { id: item.message.id } }" class="chat-details">{{ t('thread.details') }}</RouterLink>
      </article>
    </div>
    <div v-if="last > 1" class="list-pager thread-pager">
      <el-pagination
        background
        layout="prev, pager, next"
        :total="view.total"
        :current-page="page"
        :page-size="size"
        @current-change="(target: number) => go(target, size)"
      />
    </div>
  </template>
</template>
