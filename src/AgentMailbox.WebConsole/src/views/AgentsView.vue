<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type AgentAppearance, type AgentEntry } from '../api'
import AgentTable from '../components/AgentTable.vue'
import { errorText } from '../format'

const { t } = useI18n()
const agents = ref<AgentEntry[]>([])
const keyword = ref('')
const machine = ref('')
const error = ref('')
const loading = ref(false)

const machines = computed(() => [...new Set(agents.value.map((agent) => agent.machine))].sort())

const shown = computed(() => {
  const text = keyword.value.trim().toLowerCase()
  return agents.value.filter(
    (agent) =>
      (machine.value === '' || agent.machine === machine.value) &&
      (text === '' ||
        [agent.address, agent.appearance.display_name ?? '', agent.profile?.description ?? '', agent.profile?.model ?? ''].some((v) => v.toLowerCase().includes(text))),
  )
})

async function load() {
  loading.value = true
  try {
    agents.value = await api.agents()
    error.value = ''
  } catch (e) {
    error.value = errorText(e)
  } finally {
    loading.value = false
  }
}

function saved(address: string, appearance: AgentAppearance) {
  agents.value = agents.value.map((agent) => (agent.address === address ? { ...agent, appearance } : agent))
}

onMounted(load)
</script>

<template>
  <div class="page-head">
    <div>
      <h1 class="page-title">{{ t('agents.title') }}</h1>
      <p class="page-lead">{{ t('agents.lead') }}</p>
    </div>
  </div>
  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />

  <section class="panel">
    <div class="toolbar">
      <el-input v-model="keyword" class="toolbar-search" clearable :placeholder="t('agents.search')" />
      <el-select v-model="machine" class="toolbar-select" clearable :placeholder="t('agents.allMachines')">
        <el-option v-for="m in machines" :key="m" :label="m" :value="m" />
      </el-select>
      <span class="toolbar-count">{{ t('agents.count', { n: shown.length }) }}</span>
    </div>
    <AgentTable :agents="shown" :loading="loading" :empty-text="t('agents.empty')" @saved="saved" />
  </section>
</template>
