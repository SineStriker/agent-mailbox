<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { api } from './api'
import { elementLocale } from './i18n'
import LocaleSelect from './LocaleSelect.vue'
import { session, setSession } from './session'

const { t } = useI18n()
const route = useRoute()
const router = useRouter()

async function logout() {
  try {
    await api.logout()
  } finally {
    setSession(null)
    await router.push({ name: 'login' })
  }
}

/** Returns the menu entry of the current page, so that a detail page highlights its section. */
function activeMenu(path: string): string {
  const sections = ['/review', '/messages', '/admin/users', '/admin/machines', '/admin/audit', '/account']
  return sections.find((section) => path.startsWith(section)) ?? '/'
}
</script>

<template>
  <el-config-provider :locale="elementLocale">
    <header class="layout-header">
      <span class="brand">{{ t('common.brand') }}</span>
      <el-menu v-if="session" mode="horizontal" router :default-active="activeMenu(route.path)" :ellipsis="false">
        <el-menu-item index="/">{{ t('nav.overview') }}</el-menu-item>
        <el-menu-item index="/review">{{ t('nav.review') }}</el-menu-item>
        <el-menu-item index="/messages">{{ t('nav.messages') }}</el-menu-item>
        <template v-if="session.admin">
          <el-menu-item index="/admin/users">{{ t('nav.users') }}</el-menu-item>
          <el-menu-item index="/admin/machines">{{ t('nav.allMachines') }}</el-menu-item>
          <el-menu-item index="/admin/audit">{{ t('nav.audit') }}</el-menu-item>
        </template>
      </el-menu>
      <span v-else class="spacer" />
      <LocaleSelect />
      <template v-if="session">
        <el-button link @click="router.push('/account')">{{ session.user }}</el-button>
        <el-button size="small" @click="logout">{{ t('nav.logout') }}</el-button>
      </template>
    </header>
    <main class="layout-main">
      <RouterView />
    </main>
  </el-config-provider>
</template>
