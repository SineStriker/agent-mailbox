<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type MessageEntry, type ThreadView } from '../api'
import { avatarColor, avatarInitial } from '../avatar'
import { arrange } from '../conversation'
import { errorText, formatTime, recipients } from '../format'
import { valueLabel } from '../i18n'
import { renderMarkdown } from '../markdown'

const props = defineProps<{ id: string }>()

/** The interval of the automatic refresh, see docs/Review.md section 8.5. */
const refreshInterval = 10_000

const { t } = useI18n()
const view = ref<ThreadView | null>(null)
const error = ref('')
let timer: ReturnType<typeof setInterval> | undefined

const items = computed(() => (view.value ? arrange(view.value.messages) : []))

/** The HTML of each body, rendered once per loaded version of the conversation. */
const bodies = computed(() => new Map((view.value?.messages ?? []).map((message) => [message.id, renderMarkdown(message.body ?? '')])))

const avatar = (address: string) => avatarColor(view.value?.avatars[address])

function nearBottom(): boolean {
  const element = document.scrollingElement
  return element === null || element.scrollHeight - element.scrollTop - element.clientHeight < 80
}

function scrollToBottom() {
  window.scrollTo({ top: document.documentElement.scrollHeight })
}

async function load(first: boolean) {
  // A refresh keeps the position unless the newest message was in view, as in instant messengers.
  const follow = first || nearBottom()
  const known = view.value?.messages.at(-1)?.id
  try {
    view.value = await api.thread(props.id)
    error.value = ''
  } catch (e) {
    error.value = errorText(e)
    return
  }
  if (follow && view.value.messages.at(-1)?.id !== known) {
    await nextTick()
    scrollToBottom()
  }
}

function jumpTo(message: MessageEntry) {
  const element = document.getElementById(`m-${message.id}`)
  element?.scrollIntoView({ block: 'center', behavior: 'smooth' })
  element?.classList.add('flash')
  setTimeout(() => element?.classList.remove('flash'), 1500)
}

onMounted(async () => {
  await load(true)
  timer = setInterval(() => void load(false), refreshInterval)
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
    <p v-if="view.omitted > 0 || view.hidden > 0" class="hint">
      <span v-if="view.omitted > 0">{{ t('thread.omitted', { count: view.omitted }) }}</span>
      <span v-if="view.hidden > 0">{{ t('thread.hidden', { count: view.hidden }) }}</span>
    </p>
    <div class="chat">
      <article
        v-for="item in items"
        :id="`m-${item.message.id}`"
        :key="item.message.id"
        class="chat-message"
        :class="{ continued: item.continued }"
      >
        <div class="chat-gutter">
          <span v-if="!item.continued" class="chat-avatar" :style="{ background: avatar(item.message.from) }" aria-hidden="true">
            {{ avatarInitial(item.message.from) }}
          </span>
          <time v-else class="chat-time-hover" :datetime="item.message.submitted_at" :title="formatTime(item.message.submitted_at)">
            {{ formatTime(item.message.submitted_at).slice(11, 16) }}
          </time>
        </div>
        <div class="chat-main">
          <button v-if="item.quote?.kind === 'shown'" type="button" class="chat-quote" @click="jumpTo(item.quote.message)">
            <span class="chat-quote-avatar" :style="{ background: avatar(item.quote.message.from) }" aria-hidden="true">
              {{ avatarInitial(item.quote.message.from) }}
            </span>
            <span class="chat-quote-from">{{ item.quote.message.from }}</span>
            <span class="chat-quote-text">{{ item.quote.firstLine || item.quote.message.subject }}</span>
          </button>
          <div v-else-if="item.quote?.kind === 'missing'" class="chat-quote missing">{{ t('thread.missingOriginal') }}</div>
          <header v-if="!item.continued" class="chat-header">
            <span class="chat-from">{{ item.message.from }}</span>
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
  </template>
</template>
