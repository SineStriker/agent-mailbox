<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type MessageEntry } from '../api'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'

const props = defineProps<{ id: string }>()

const { t } = useI18n()
const message = ref<MessageEntry | null>(null)
const error = ref('')

onMounted(async () => {
  try {
    message.value = await api.message(props.id)
  } catch (e) {
    error.value = errorText(e)
  }
})
</script>

<template>
  <el-breadcrumb separator="/" class="crumbs">
    <el-breadcrumb-item :to="{ name: 'messages' }">{{ t('message.back') }}</el-breadcrumb-item>
    <el-breadcrumb-item v-if="message">{{ message.subject }}</el-breadcrumb-item>
  </el-breadcrumb>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />
  <template v-if="message">
    <h1 class="page-title">{{ message.subject }}</h1>
    <el-card shadow="never">
      <el-descriptions :column="2" border size="small">
        <el-descriptions-item :label="t('common.from')">{{ message.from }}</el-descriptions-item>
        <el-descriptions-item :label="t('common.to')">{{ message.to.join(', ') }}</el-descriptions-item>
        <el-descriptions-item v-if="message.cc && message.cc.length > 0" :label="t('common.cc')">{{ message.cc.join(', ') }}</el-descriptions-item>
        <el-descriptions-item :label="t('common.kind')">{{ valueLabel('kind', message.kind) }}</el-descriptions-item>
        <el-descriptions-item :label="t('common.created')">{{ formatTime(message.created_at) }}</el-descriptions-item>
        <el-descriptions-item :label="t('common.submitted')">{{ formatTime(message.submitted_at) }}</el-descriptions-item>
        <el-descriptions-item :label="t('message.id')"><span class="mono">{{ message.id }}</span></el-descriptions-item>
        <el-descriptions-item :label="t('message.thread')"><RouterLink :to="{ name: 'thread', params: { id: message.thread } }" class="mono">{{ message.thread }}</RouterLink></el-descriptions-item>
        <el-descriptions-item v-if="message.in_reply_to" :label="t('message.inReplyTo')"><span class="mono">{{ message.in_reply_to }}</span></el-descriptions-item>
      </el-descriptions>
      <p class="hint stack">{{ t('message.asSubmitted') }}</p>
      <pre class="body-text">{{ message.body }}</pre>
    </el-card>
    <h2 class="section-title">{{ t('message.recipients') }}</h2>
    <el-table :data="message.recipients">
      <el-table-column prop="address" :label="t('message.recipient')" />
      <el-table-column :label="t('common.status')">
        <template #default="{ row }">{{ valueLabel('status', row.status) }}</template>
      </el-table-column>
      <el-table-column :label="t('common.updated')">
        <template #default="{ row }">{{ formatTime(row.updated_at) }}</template>
      </el-table-column>
    </el-table>
  </template>
</template>
