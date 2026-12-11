<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type MessageEntry } from '../api'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'

const { t } = useI18n()
const messages = ref<MessageEntry[]>([])
const machine = ref('')
const text = ref('')
const error = ref('')
const busy = ref(false)
const more = ref(false)
const pageSize = 50

async function load(append: boolean) {
  busy.value = true
  error.value = ''
  try {
    const before = append ? messages.value.at(-1)?.id : undefined
    const page = await api.messages({ machine: machine.value.trim(), q: text.value.trim(), before, limit: pageSize })
    messages.value = append ? [...messages.value, ...page] : page
    more.value = page.length === pageSize
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}

const statuses = (message: MessageEntry) => [...new Set(message.recipients.map((r) => r.status))]

onMounted(() => load(false))
</script>

<template>
  <h1 class="page-title">{{ t('messages.title') }}</h1>
  <p class="hint">{{ t('messages.hint') }}</p>
  <form class="toolbar" @submit.prevent="load(false)">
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
  <div v-if="more" class="actions">
    <el-button :loading="busy" @click="load(true)">{{ t('messages.older') }}</el-button>
  </div>
</template>
