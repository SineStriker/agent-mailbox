<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type AgentAppearance, type AgentEntry } from '../api'
import { avatarColor, avatarPalette, avatarPresets, presetUrl } from '../avatar'
import { errorText, formatTime } from '../format'
import { valueLabel } from '../i18n'
import AgentAvatar from './AgentAvatar.vue'
import AgentName from './AgentName.vue'

/**
 * The list of agents with their reported profiles and appearances, and the dialog that edits an appearance. The agents
 * page and the profile tab of a machine show the same list, see docs/Review.md section 8.5.
 */
withDefaults(defineProps<{ agents: AgentEntry[]; loading?: boolean; showMachine?: boolean; emptyText: string }>(), {
  loading: false,
  showMachine: true,
})
const emit = defineEmits<{ saved: [address: string, appearance: AgentAppearance] }>()

/** The largest number of characters of a display name, as the hub enforces. */
const maxDisplayName = 40

const { t } = useI18n()
const busy = ref(false)
/** The address of the agent being edited, or an empty string if the dialog is closed. */
const target = ref('')
const form = reactive<{ displayName: string; color: number; icon: string }>({ displayName: '', color: 0, icon: '' })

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

function edit(agent: AgentEntry) {
  target.value = agent.address
  form.displayName = agent.appearance.display_name ?? ''
  form.color = agent.appearance.color
  form.icon = agent.appearance.icon ?? ''
}

async function save() {
  busy.value = true
  try {
    emit('saved', target.value, await api.setAppearance(target.value, preview.value))
    ElMessage.success(t('agents.saved'))
    target.value = ''
  } catch (e) {
    ElMessage.error(errorText(e))
  } finally {
    busy.value = false
  }
}

</script>

<template>
  <el-table v-loading="loading" :data="agents" class="data-table" :empty-text="emptyText">
    <el-table-column :label="t('agents.agent')" min-width="200">
      <template #default="{ row }">
        <div class="identity">
          <AgentAvatar :address="row.address" :appearance="row.appearance" />
          <AgentName class="identity-text agent-name-stacked" :address="row.address" :appearance="row.appearance" />
        </div>
      </template>
    </el-table-column>
    <el-table-column v-if="showMachine" :label="t('common.machine')" min-width="130">
      <template #default="{ row }">
        <RouterLink :to="{ name: 'machine', params: { id: row.machine } }" class="mono">{{ row.machine }}</RouterLink>
        <span class="status agent-machine-state" :class="row.online ? 'status-ok' : 'status-off'">{{ valueLabel('state', row.online ? 'online' : 'offline') }}</span>
      </template>
    </el-table-column>
    <el-table-column :label="t('machine.harness')" min-width="120">
      <template #default="{ row }">
        <template v-if="row.profile?.harness">{{ row.profile.harness }} <span class="muted">{{ row.profile.harness_version ?? '' }}</span></template>
        <span v-else class="muted">{{ t('common.none') }}</span>
      </template>
    </el-table-column>
    <el-table-column :label="t('machine.model')" min-width="120">
      <template #default="{ row }">
        <span v-if="row.profile?.model" class="chip mono">{{ row.profile.model }}</span>
        <span v-else class="muted">{{ t('common.none') }}</span>
      </template>
    </el-table-column>
    <el-table-column :label="t('machine.description')" min-width="200" show-overflow-tooltip>
      <template #default="{ row }">{{ row.profile?.description ?? '' }}</template>
    </el-table-column>
    <el-table-column :label="t('machine.wake')" width="100">
      <template #default="{ row }">
        <span v-if="row.profile?.wake" class="status status-ok">{{ t('machine.wakeRegistered') }}</span>
        <span v-else class="muted">{{ t('common.none') }}</span>
      </template>
    </el-table-column>
    <el-table-column :label="t('machine.lastActive')" width="190">
      <template #default="{ row }"><span class="muted">{{ row.last_active ? formatTime(row.last_active) : t('common.none') }}</span></template>
    </el-table-column>
    <el-table-column width="90" align="right" fixed="right">
      <template #default="{ row }">
        <el-button size="small" @click="edit(row)">{{ t('agents.edit') }}</el-button>
      </template>
    </el-table-column>
  </el-table>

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
