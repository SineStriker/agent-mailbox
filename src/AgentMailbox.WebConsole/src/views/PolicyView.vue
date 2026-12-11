<script setup lang="ts">
import { ElMessage } from 'element-plus'
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api } from '../api'
import { errorText } from '../format'
import { valueLabel } from '../i18n'
import {
  kinds,
  moveRule,
  newRule,
  operations,
  parsePolicy,
  policyJson,
  stages,
  type PolicyForm,
} from '../policy'

const props = defineProps<{ machine: string }>()

const { t } = useI18n()
const form = ref<PolicyForm | null>(null)
const text = ref('')
const saved = ref('')
const jsonMode = ref(false)
const machines = ref<string[]>([])
const error = ref('')
const busy = ref(false)

/** The JSON text of the current editor, in the canonical form of policyJson when the form is shown. */
const current = computed(() => (jsonMode.value || form.value === null ? text.value : policyJson(form.value)))
const dirty = computed(() => current.value !== saved.value)

function load(json: string) {
  // The hub returns a normalized policy, which the form can always show.
  saved.value = policyJson(parsePolicy(json))
  form.value = parsePolicy(saved.value)
  text.value = saved.value
}

onMounted(async () => {
  try {
    load(await api.policy(props.machine))
  } catch (e) {
    error.value = errorText(e)
  }
  try {
    machines.value = (await api.machines()).map((machine) => machine.id)
  } catch {
    // The machine list only offers choices; any machine identifier can still be typed.
  }
})

function showJson() {
  if (form.value !== null) {
    text.value = policyJson(form.value)
  }
  error.value = ''
  jsonMode.value = true
}

function showForm() {
  try {
    form.value = parsePolicy(text.value)
    error.value = ''
    jsonMode.value = false
  } catch (e) {
    error.value = t('policy.notForm', { detail: e instanceof Error ? e.message : String(e) })
  }
}

function discard() {
  form.value = parsePolicy(saved.value)
  text.value = saved.value
  error.value = ''
}

async function save() {
  busy.value = true
  error.value = ''
  try {
    load(await api.setPolicy(props.machine, current.value))
    ElMessage.success(t('policy.saved'))
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <h1 class="page-title">{{ t('policy.title', { machine }) }}</h1>
  <p class="hint">{{ t('policy.hint') }}</p>
  <div class="actions">
    <el-button v-if="jsonMode" @click="showForm">{{ t('policy.editForm') }}</el-button>
    <el-button v-else :disabled="form === null" @click="showJson">{{ t('policy.editJson') }}</el-button>
  </div>

  <el-input v-if="jsonMode" v-model="text" type="textarea" class="mono policy-block" :rows="24" spellcheck="false" />

  <template v-else-if="form">
    <el-card v-for="stage in stages" :key="stage" class="policy-block" shadow="never">
      <template #header>
        <strong>{{ t(stage === 'outbound' ? 'policy.outbound' : 'policy.inbound') }}</strong>
        <span class="hint policy-stage-hint">{{ t(stage === 'outbound' ? 'policy.outboundHint' : 'policy.inboundHint') }}</span>
      </template>

      <el-table :data="form[stage].rules" :empty-text="t('policy.noRules')">
        <el-table-column :label="t('policy.order')" width="60">
          <template #default="{ $index }">{{ $index + 1 }}</template>
        </el-table-column>
        <el-table-column :label="t('policy.fromMachine')" min-width="150">
          <template #default="{ row }">
            <el-select v-model="row.match.from_machine" filterable allow-create clearable :placeholder="t('policy.any')">
              <el-option v-for="id in machines" :key="id" :label="id" :value="id" />
            </el-select>
          </template>
        </el-table-column>
        <el-table-column :label="t('policy.fromAgent')" min-width="130">
          <template #default="{ row }">
            <el-input v-model="row.match.from_agent" clearable :placeholder="t('policy.any')" />
          </template>
        </el-table-column>
        <el-table-column :label="t('policy.toAgent')" min-width="130">
          <template #default="{ row }">
            <el-input v-model="row.match.to_agent" clearable :placeholder="t('policy.any')" />
          </template>
        </el-table-column>
        <el-table-column :label="t('policy.kind')" min-width="120">
          <template #default="{ row }">
            <el-select v-model="row.match.kind" clearable :placeholder="t('policy.any')">
              <el-option v-for="kind in kinds" :key="kind" :label="valueLabel('kind', kind)" :value="kind" />
            </el-select>
          </template>
        </el-table-column>
        <el-table-column :label="t('policy.op')" min-width="130">
          <template #default="{ row }">
            <el-select v-model="row.match.op" clearable :placeholder="t('policy.any')">
              <el-option v-for="op in operations" :key="op" :label="valueLabel('op', op)" :value="op" />
            </el-select>
          </template>
        </el-table-column>
        <el-table-column :label="t('policy.then')" min-width="130">
          <template #default="{ row }">
            <el-select v-model="row.policy">
              <el-option value="auto" :label="valueLabel('mode', 'auto')" />
              <el-option value="review" :label="valueLabel('mode', 'review')" />
            </el-select>
          </template>
        </el-table-column>
        <el-table-column width="250">
          <template #default="{ $index }">
            <el-button size="small" :disabled="$index === 0" @click="moveRule(form[stage].rules, $index, -1)">{{ t('policy.up') }}</el-button>
            <el-button size="small" :disabled="$index === form[stage].rules.length - 1" @click="moveRule(form[stage].rules, $index, 1)">{{ t('policy.down') }}</el-button>
            <el-button size="small" type="danger" plain @click="form[stage].rules.splice($index, 1)">{{ t('policy.remove') }}</el-button>
          </template>
        </el-table-column>
      </el-table>

      <div class="actions policy-footer">
        <el-button @click="form[stage].rules.push(newRule())">{{ t('policy.addRule') }}</el-button>
        <span>{{ t('policy.otherwise') }}</span>
        <el-select v-model="form[stage].default" class="policy-default">
          <el-option value="auto" :label="valueLabel('mode', 'auto')" />
          <el-option value="review" :label="valueLabel('mode', 'review')" />
        </el-select>
      </div>
    </el-card>
  </template>

  <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon class="stack" />
  <div class="actions">
    <el-button type="primary" :loading="busy" :disabled="!dirty" @click="save">{{ t('common.save') }}</el-button>
    <el-button :disabled="busy || !dirty" @click="discard">{{ t('policy.discard') }}</el-button>
  </div>
</template>
