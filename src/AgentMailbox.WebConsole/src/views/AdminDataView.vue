<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type CleanupCounts, type DataSummary } from '../api'
import { errorText } from '../format'
import { askPassword } from './confirm'
import { cleanupPresets, cutoffBefore, formatBytes, maxRetentionDays, minRetentionDays } from './data'

const { t } = useI18n()
const summary = ref<DataSummary | null>(null)
const error = ref('')
const busy = ref(false)

/** The manual cleanup: the age in days and the categories. */
const days = ref<number>(90)
const custom = ref(false)
const messages = ref(true)
const audit = ref(true)
const preview = ref<CleanupCounts | null>(null)
const previewTotal = computed(() =>
  preview.value === null ? 0 : (messages.value ? preview.value.messages : 0) + (audit.value ? preview.value.audit_records + preview.value.file_writes : 0),
)

/** The automatic cleanup: whether each category is removed, and after how many days. */
const keepMessages = ref(false)
const messageDays = ref(365)
const keepAudit = ref(false)
const auditDays = ref(365)
const retentionChanged = computed(
  () =>
    summary.value !== null &&
    ((keepMessages.value ? messageDays.value : undefined) !== summary.value.message_retention_days ||
      (keepAudit.value ? auditDays.value : undefined) !== summary.value.audit_retention_days),
)

function showSummary(data: DataSummary) {
  summary.value = data
  keepMessages.value = data.message_retention_days !== undefined
  messageDays.value = data.message_retention_days ?? messageDays.value
  keepAudit.value = data.audit_retention_days !== undefined
  auditDays.value = data.audit_retention_days ?? auditDays.value
}

async function load() {
  try {
    showSummary(await api.dataSummary())
    await loadPreview()
  } catch (e) {
    error.value = errorText(e)
  }
}

async function loadPreview() {
  try {
    preview.value = await api.previewCleanup(cutoffBefore(days.value))
  } catch (e) {
    preview.value = null
    error.value = errorText(e)
  }
}

watch(days, () => void loadPreview())

function choose(preset: number | 'custom') {
  custom.value = preset === 'custom'
  if (preset !== 'custom') {
    days.value = preset
  }
}

async function confirmed(message: string, action: (password: string) => Promise<string>) {
  const password = await askPassword(message)
  if (password === null) {
    return
  }
  busy.value = true
  try {
    ElMessage.success(await action(password))
    await load()
  } catch (e) {
    ElMessage.error(errorText(e))
  } finally {
    busy.value = false
  }
}

function cleanup() {
  const before = cutoffBefore(days.value)
  return confirmed(t('data.cleanupConfirm', { days: days.value, n: previewTotal.value }), async (password) => {
    const removed = await api.cleanup(before, messages.value, audit.value, password)
    return t('data.cleanupDone', { messages: removed.messages, audit: removed.audit_records + removed.file_writes })
  })
}

function saveRetention() {
  return confirmed(t('data.retentionConfirm'), async (password) => {
    showSummary(await api.setRetention(keepMessages.value ? messageDays.value : null, keepAudit.value ? auditDays.value : null, password))
    return t('data.retentionSaved')
  })
}

function vacuum() {
  return confirmed(t('data.vacuumConfirm'), async (password) => {
    const before = summary.value?.database_bytes ?? 0
    const after = await api.vacuum(password)
    return t('data.vacuumDone', { before: formatBytes(before), after: formatBytes(after.database_bytes) })
  })
}

onMounted(load)
</script>

<template>
  <div class="page-head">
    <div>
      <h1 class="page-title">{{ t('data.title') }}</h1>
      <p class="page-lead">{{ t('data.lead') }}</p>
    </div>
  </div>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />

  <div v-if="summary" class="stat-grid">
    <div class="stat">
      <span class="stat-label">{{ t('data.messages') }}</span>
      <span class="stat-value">{{ summary.messages.toLocaleString() }}</span>
    </div>
    <div class="stat">
      <span class="stat-label">{{ t('data.auditRecords') }}</span>
      <span class="stat-value">{{ summary.audit_records.toLocaleString() }}</span>
    </div>
    <div class="stat">
      <span class="stat-label">{{ t('data.fileWrites') }}</span>
      <span class="stat-value">{{ summary.file_writes.toLocaleString() }}</span>
    </div>
    <div class="stat">
      <span class="stat-label">{{ t('data.databaseSize') }}</span>
      <span class="stat-value">{{ formatBytes(summary.database_bytes) }}</span>
    </div>
  </div>

  <section class="panel">
    <header class="panel-header">
      <h2 class="panel-title">{{ t('data.cleanupTitle') }}</h2>
      <span class="hint">{{ t('data.cleanupHint') }}</span>
    </header>
    <div class="data-row">
      <span class="data-label">{{ t('data.olderThan') }}</span>
      <el-radio-group :model-value="custom ? 'custom' : days" @change="(v: string | number | boolean | undefined) => choose(v as number | 'custom')">
        <el-radio-button v-for="preset in cleanupPresets" :key="preset" :value="preset">{{ t('data.daysAgo', { n: preset }) }}</el-radio-button>
        <el-radio-button value="custom">{{ t('data.custom') }}</el-radio-button>
      </el-radio-group>
      <el-input-number v-if="custom" v-model="days" :min="1" :max="36500" :step="30" />
    </div>
    <div class="data-row">
      <span class="data-label">{{ t('data.categories') }}</span>
      <el-checkbox v-model="messages">{{ t('data.messagesCount', { n: preview?.messages ?? 0 }) }}</el-checkbox>
      <el-checkbox v-model="audit">{{ t('data.auditCount', { n: (preview?.audit_records ?? 0) + (preview?.file_writes ?? 0) }) }}</el-checkbox>
    </div>
    <div class="form-actions">
      <el-button type="danger" :loading="busy" :disabled="(!messages && !audit) || previewTotal === 0" @click="cleanup">
        {{ t('data.cleanup', { n: previewTotal }) }}
      </el-button>
    </div>
  </section>

  <section class="panel">
    <header class="panel-header">
      <h2 class="panel-title">{{ t('data.retentionTitle') }}</h2>
      <span class="hint">{{ t('data.retentionHint') }}</span>
    </header>
    <div class="data-row">
      <el-switch v-model="keepMessages" />
      <span class="data-label">{{ t('data.retainMessages') }}</span>
      <el-input-number v-model="messageDays" :disabled="!keepMessages" :min="minRetentionDays" :max="maxRetentionDays" :step="30" />
      <span class="muted">{{ t('data.days') }}</span>
    </div>
    <div class="data-row">
      <el-switch v-model="keepAudit" />
      <span class="data-label">{{ t('data.retainAudit') }}</span>
      <el-input-number v-model="auditDays" :disabled="!keepAudit" :min="minRetentionDays" :max="maxRetentionDays" :step="30" />
      <span class="muted">{{ t('data.days') }}</span>
    </div>
    <div class="form-actions">
      <el-button type="primary" :loading="busy" :disabled="!retentionChanged" @click="saveRetention">{{ t('common.save') }}</el-button>
    </div>
  </section>

  <section v-if="summary" class="panel panel-row">
    <div>
      <h2 class="panel-title">{{ t('data.vacuumTitle') }}</h2>
      <p class="hint">{{ t('data.vacuumHint') }}</p>
    </div>
    <el-button :loading="busy" @click="vacuum">{{ t('data.vacuum') }}</el-button>
  </section>
</template>
