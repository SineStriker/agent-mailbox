<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'

import { api, type RegistrationStatus } from '../api'
import { errorText } from '../format'

const { t } = useI18n()
const router = useRouter()
const name = ref('')
const password = ref('')
const repeated = ref('')
const error = ref('')
const busy = ref(false)
const status = ref<RegistrationStatus | null>(null)

onMounted(async () => {
  try {
    status.value = await api.registration()
  } catch (e) {
    error.value = errorText(e)
  }
})

async function submit() {
  if (password.value !== repeated.value) {
    error.value = t('register.differ')
    return
  }
  busy.value = true
  error.value = ''
  try {
    const user = name.value.trim()
    await api.register(user, password.value)
    password.value = ''
    repeated.value = ''
    await router.replace({ name: 'login', query: { user } })
  } catch (e) {
    error.value = errorText(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="auth-page">
    <el-card shadow="never">
      <template #header>{{ t('register.title') }}</template>
      <template v-if="status?.open">
        <el-alert v-if="status.first" type="warning" :title="t('register.first')" :closable="false" show-icon class="stack" />
        <el-form label-position="top" @submit.prevent="submit">
          <el-form-item :label="t('common.user')">
            <el-input v-model="name" autocomplete="username" required pattern="[a-z0-9\-]{1,32}" :placeholder="t('register.nameRule')" />
          </el-form-item>
          <el-form-item :label="t('common.password')">
            <el-input v-model="password" type="password" show-password autocomplete="new-password" required minlength="8" :placeholder="t('register.passwordRule')" />
          </el-form-item>
          <el-form-item :label="t('register.repeat')">
            <el-input v-model="repeated" type="password" show-password autocomplete="new-password" required />
          </el-form-item>
          <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon />
          <el-form-item>
            <el-button type="primary" native-type="submit" :loading="busy" class="full-width">{{ t('register.submit') }}</el-button>
          </el-form-item>
        </el-form>
      </template>
      <el-alert v-else-if="status" type="info" :title="t('register.closed')" :closable="false" show-icon />
      <el-alert v-else-if="error" type="error" :title="error" :closable="false" show-icon />
      <div class="auth-footer"><RouterLink to="/login">{{ t('register.login') }}</RouterLink></div>
    </el-card>
  </div>
</template>
