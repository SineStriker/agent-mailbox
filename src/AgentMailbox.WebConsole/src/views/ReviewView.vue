<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, ApiError, type ReviewEntry } from '../api'
import { editOf, errorText, formatTime, recipients } from '../format'
import { valueLabel } from '../i18n'

const { t } = useI18n()

/** The interval of the automatic refresh while no item is being edited or rejected. */
const refreshInterval = 10_000

const items = ref<ReviewEntry[]>([])
const selectedId = ref<string | null>(null)
const mode = ref<'view' | 'edit' | 'reject'>('view')
const subject = ref('')
const body = ref('')
const comment = ref('')
const error = ref('')
const busy = ref(false)
let timer: ReturnType<typeof setInterval> | undefined

const selected = computed(() => items.value.find((item) => item.item_id === selectedId.value) ?? null)

async function refresh() {
  try {
    items.value = await api.reviewItems()
    if (selected.value === null) {
      selectedId.value = items.value[0]?.item_id ?? null
      mode.value = 'view'
    }
  } catch (e) {
    error.value = errorText(e)
  }
}

function select(item: ReviewEntry) {
  selectedId.value = item.item_id
  mode.value = 'view'
  error.value = ''
}

function startEdit() {
  if (selected.value) {
    subject.value = selected.value.message.subject
    body.value = selected.value.message.body ?? ''
    mode.value = 'edit'
  }
}

function startReject() {
  comment.value = ''
  mode.value = 'reject'
}

/** Runs a decision, then removes the item. An item decided elsewhere is removed as well. */
async function decide(action: () => Promise<void>, done: 'review.approved' | 'review.approvedEdited' | 'review.rejected') {
  const item = selected.value
  if (!item) {
    return
  }
  busy.value = true
  error.value = ''
  try {
    await action()
    ElMessage.success(t(done, { subject: item.message.subject }))
  } catch (e) {
    if (!(e instanceof ApiError && (e.code === 'already_decided' || e.code === 'not_found'))) {
      error.value = errorText(e)
      return
    }
    ElMessage.info(t('review.decidedElsewhere', { subject: item.message.subject }))
  } finally {
    busy.value = false
  }
  selectedId.value = null
  await refresh()
}

function approve() {
  const item = selected.value
  if (item) {
    void decide(() => api.approve(item.item_id), 'review.approved')
  }
}

function approveEdited() {
  const item = selected.value
  if (!item) {
    return
  }
  const edit = editOf(item.message, subject.value, body.value)
  if (edit === undefined) {
    error.value = t('review.unchanged')
    return
  }
  void decide(() => api.approve(item.item_id, edit), 'review.approvedEdited')
}

function reject() {
  const item = selected.value
  if (item) {
    void decide(() => api.reject(item.item_id, comment.value), 'review.rejected')
  }
}

onMounted(async () => {
  await refresh()
  timer = setInterval(() => {
    if (mode.value === 'view' && !busy.value) {
      void refresh()
    }
  }, refreshInterval)
})

onUnmounted(() => clearInterval(timer))
</script>

<template>
  <h1 class="page-title">{{ t('review.title') }}</h1>
  <el-empty v-if="items.length === 0" :description="t('review.empty')" />
  <div v-else class="review-layout">
    <el-card shadow="never" body-style="padding: 0">
      <div
        v-for="item in items"
        :key="item.item_id"
        class="review-item"
        :class="{ active: item.item_id === selectedId }"
        @click="select(item)"
      >
        <div class="secondary">
          <el-tag size="small" :type="item.stage === 'outbound' ? 'warning' : 'primary'">{{ valueLabel('stage', item.stage) }}</el-tag>
          <RouterLink :to="{ name: 'machine', params: { id: item.machine } }" class="mono" @click.stop>{{ item.machine }}</RouterLink>
          · {{ formatTime(item.created_at) }}
        </div>
        <div class="subject">{{ item.message.subject }}</div>
        <div class="secondary">{{ item.message.from }} → {{ recipients(item.message).join(', ') }}</div>
      </div>
    </el-card>

    <el-card v-if="selected" shadow="never">
      <el-descriptions :column="1" border size="small">
        <el-descriptions-item :label="t('review.stage')">
          {{ t('review.stageOn', { stage: valueLabel('stage', selected.stage), machine: selected.machine }) }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('common.from')">{{ selected.message.from }}</el-descriptions-item>
        <el-descriptions-item :label="t('common.to')">{{ selected.message.to.join(', ') }}</el-descriptions-item>
        <el-descriptions-item v-if="selected.message.cc?.length" :label="t('common.cc')">{{ selected.message.cc.join(', ') }}</el-descriptions-item>
        <el-descriptions-item :label="t('common.kind')">{{ valueLabel('kind', selected.message.kind) }}</el-descriptions-item>
        <el-descriptions-item :label="t('review.date')">{{ formatTime(selected.message.created_at) }}</el-descriptions-item>
        <el-descriptions-item :label="t('review.message')"><span class="mono">{{ selected.message.id }}</span></el-descriptions-item>
      </el-descriptions>

      <el-form v-if="mode === 'edit'" label-position="top" class="stack">
        <el-form-item :label="t('common.subject')"><el-input v-model="subject" /></el-form-item>
        <el-form-item :label="t('review.body')"><el-input v-model="body" type="textarea" :rows="16" /></el-form-item>
      </el-form>
      <template v-else>
        <h2 class="section-title">{{ selected.message.subject }}</h2>
        <!-- The body is untrusted text and is rendered only through text interpolation, never as HTML. -->
        <pre class="body-text">{{ selected.message.body ?? '' }}</pre>
      </template>

      <el-form v-if="mode === 'reject'" label-position="top" class="stack">
        <el-form-item :label="t('review.comment')"><el-input v-model="comment" type="textarea" :rows="4" /></el-form-item>
      </el-form>
      <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />

      <div class="actions">
        <template v-if="mode === 'view'">
          <el-button type="primary" :loading="busy" @click="approve">{{ t('review.approve') }}</el-button>
          <el-button :disabled="busy" @click="startEdit">{{ t('review.edit') }}</el-button>
          <el-button type="danger" plain :disabled="busy" @click="startReject">{{ t('review.reject') }}</el-button>
        </template>
        <template v-else-if="mode === 'edit'">
          <el-button type="primary" :loading="busy" @click="approveEdited">{{ t('review.approveEdited') }}</el-button>
          <el-button :disabled="busy" @click="mode = 'view'">{{ t('common.cancel') }}</el-button>
        </template>
        <template v-else>
          <el-button type="danger" :loading="busy" @click="reject">{{ t('review.reject') }}</el-button>
          <el-button :disabled="busy" @click="mode = 'view'">{{ t('common.cancel') }}</el-button>
        </template>
      </div>
    </el-card>
  </div>
</template>
