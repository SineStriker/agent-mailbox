<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { api, sessionLifetimes, type RegistrationStatus, type SessionLifetime } from '../api'
import { errorText, safeNextPath } from '../format'
import { valueLabel } from '../i18n'
import { storedLifetime, storeLifetime } from '../lifetime'
import { setSession } from '../session'

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const user = ref(typeof route.query.user === 'string' ? route.query.user : '')
const password = ref('')
const lifetime = ref<SessionLifetime>(storedLifetime())
const error = ref('')
const busy = ref(false)
const registration = ref<RegistrationStatus | null>(null)

onMounted(async () => {
  try {
    registration.value = await api.registration()
  } catch {
    // The link to registration is optional; login works without it.
  }
})

async function submit() {
  busy.value = true
  error.value = ''
  try {
    setSession(await api.login(user.value, password.value, lifetime.value))
    storeLifetime(lifetime.value)
    password.value = ''
    await router.replace(safeNextPath(route.query.next))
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
      <template #header>{{ t('login.title') }}</template>
      <el-alert v-if="registration?.first" type="info" :closable="false" show-icon class="stack">
        <template #title>
          {{ t('login.first') }} <RouterLink to="/register">{{ t('login.register') }}</RouterLink>
        </template>
      </el-alert>
      <el-form label-position="top" @submit.prevent="submit">
        <el-form-item :label="t('common.user')">
          <el-input v-model="user" autocomplete="username" required />
        </el-form-item>
        <el-form-item :label="t('common.password')">
          <el-input v-model="password" type="password" show-password autocomplete="current-password" required />
        </el-form-item>
        <el-form-item :label="t('login.lifetime')">
          <el-select v-model="lifetime" class="full-width">
            <el-option v-for="option in sessionLifetimes" :key="option" :label="valueLabel('lifetime', option)" :value="option" />
          </el-select>
        </el-form-item>
        <el-alert v-if="error" type="error" :title="error" :closable="false" show-icon />
        <el-form-item>
          <el-button type="primary" native-type="submit" :loading="busy" class="full-width">{{ t('login.submit') }}</el-button>
        </el-form-item>
      </el-form>
      <div v-if="registration?.open && !registration.first" class="auth-footer">
        {{ t('login.noAccount') }} <RouterLink to="/register">{{ t('login.register') }}</RouterLink>
      </div>
    </el-card>
  </div>
</template>
