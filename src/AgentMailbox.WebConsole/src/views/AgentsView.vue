<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, onMounted, reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type AgentAppearance, type AgentEntry } from '../api'
import { avatarColor, avatarPalette, avatarPresets, presetUrl } from '../avatar'
import AgentAvatar from '../components/AgentAvatar.vue'
import AgentName from '../components/AgentName.vue'
import { errorText } from '../format'

/** The largest number of characters of a display name, as the hub enforces, see docs/Review.md section 8.5. */
const maxDisplayName = 40

const { t } = useI18n()
const agents = ref<AgentEntry[]>([])
const keyword = ref('')
const error = ref('')
const busy = ref(false)
const loading = ref(false)
/** The address of the agent being edited, or an empty string if the dialog is closed. */
const target = ref('')
const form = reactive<{ displayName: string; color: number; icon: string }>({ displayName: '', color: 0, icon: '' })

const shown = computed(() => {
  const text = keyword.value.trim().toLowerCase()
  return text === ''
    ? agents.value
    : agents.value.filter((agent) => [agent.address, agent.appearance.display_name ?? '', agent.description ?? ''].some((v) => v.toLowerCase().includes(text)))
})

/** The appearance of the form, shown as a preview in the dialog. */
const preview = computed<AgentAppearance>(() => {
  const appearance: AgentAppearance = { color: form.color }
  if (form.displayName.trim() !== '') {
    appearance.display_name = form.displayName.trim()
  }
  if (form.icon !== '') {
    appearance.icon = form.icon
  }
  return appearance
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

function edit(agent: AgentEntry) {
  target.value = agent.address
  form.displayName = agent.appearance.display_name ?? ''
  form.color = agent.appearance.color
  form.icon = agent.appearance.icon ?? ''
}

async function save() {
  busy.value = true
  try {
    const saved = await api.setAppearance(target.value, preview.value)
    agents.value = agents.value.map((agent) => (agent.address === target.value ? { ...agent, appearance: saved } : agent))
    ElMessage.success(t('agents.saved'))
    target.value = ''
  } catch (e) {
    ElMessage.error(errorText(e))
  } finally {
    busy.value = false
  }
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
      <span class="toolbar-count">{{ t('agents.count', { n: shown.length }) }}</span>
    </div>
    <el-table v-loading="loading" :data="shown" class="data-table" :empty-text="t('agents.empty')">
      <el-table-column :label="t('agents.agent')" min-width="220">
        <template #default="{ row }">
          <div class="identity">
            <AgentAvatar :address="row.address" :appearance="row.appearance" />
            <AgentName class="identity-text agent-name-stacked" :address="row.address" :appearance="row.appearance" />
          </div>
        </template>
      </el-table-column>
      <el-table-column :label="t('agents.description')" min-width="240" show-overflow-tooltip>
        <template #default="{ row }">{{ row.description ?? '' }}</template>
      </el-table-column>
      <el-table-column width="100" align="right">
        <template #default="{ row }">
          <el-button size="small" @click="edit(row)">{{ t('agents.edit') }}</el-button>
        </template>
      </el-table-column>
    </el-table>
  </section>

  <el-dialog :model-value="target !== ''" :title="t('agents.editTitle', { address: target })" width="30rem" @close="target = ''">
    <div class="appearance-preview">
      <AgentAvatar :address="target" :appearance="preview" />
      <AgentName :address="target" :appearance="preview" />
    </div>
    <el-form label-position="top" @submit.prevent="save">
      <el-form-item :label="t('agents.displayName')">
        <el-input v-model="form.displayName" :maxlength="maxDisplayName" show-word-limit :placeholder="target" />
      </el-form-item>
      <el-form-item :label="t('agents.color')">
        <div class="swatches" role="radiogroup" :aria-label="t('agents.color')">
          <button
            v-for="(color, index) in avatarPalette"
            :key="color"
            type="button"
            role="radio"
            class="swatch"
            :class="{ selected: form.color === index }"
            :aria-checked="form.color === index"
            :aria-label="t('agents.colorIndex', { n: index + 1 })"
            :style="{ background: avatarColor(index) }"
            @click="form.color = index"
          />
        </div>
      </el-form-item>
      <el-form-item :label="t('agents.icon')">
        <div class="icon-choices" role="radiogroup" :aria-label="t('agents.icon')">
          <button
            type="button"
            role="radio"
            class="icon-choice"
            :class="{ selected: form.icon === '' }"
            :aria-checked="form.icon === ''"
            :title="t('agents.initial')"
            @click="form.icon = ''"
          >
            <AgentAvatar :address="target" :appearance="{ color: form.color }" />
          </button>
          <button
            v-for="icon in avatarPresets"
            :key="icon"
            type="button"
            role="radio"
            class="icon-choice"
            :class="{ selected: form.icon === icon }"
            :aria-checked="form.icon === icon"
            :title="icon"
            @click="form.icon = icon"
          >
            <img :src="presetUrl(icon) ?? ''" alt="" />
          </button>
        </div>
      </el-form-item>
      <button type="submit" hidden />
    </el-form>
    <template #footer>
      <el-button @click="target = ''">{{ t('common.cancel') }}</el-button>
      <el-button type="primary" :loading="busy" @click="save">{{ t('common.save') }}</el-button>
    </template>
  </el-dialog>
</template>
