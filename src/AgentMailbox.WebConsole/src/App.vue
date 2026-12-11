<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { api } from './api'
import AppIcon from './components/AppIcon.vue'
import BrandMark from './components/BrandMark.vue'
import { elementLocale } from './i18n'
import LocaleSelect from './LocaleSelect.vue'
import { session, setSession } from './session'
import { setTheme, theme } from './theme'

const { t } = useI18n()
const route = useRoute()
const router = useRouter()

/** The site section of the current page, highlighted in the top bar. */
const section = computed(() => {
  if (route.path.startsWith('/console')) {
    return 'console'
  }
  return route.path === '/about' ? 'about' : route.path === '/' ? 'home' : ''
})

async function logout() {
  try {
    await api.logout()
  } finally {
    setSession(null)
    await router.push({ name: 'home' })
  }
}

function onAccountCommand(command: string) {
  if (command === 'logout') {
    void logout()
  } else {
    void router.push({ name: 'account' })
  }
}
</script>

<template>
  <el-config-provider :locale="elementLocale">
    <header class="site-header">
      <RouterLink to="/" class="brand">
        <BrandMark />
        <span>{{ t('common.brand') }}</span>
      </RouterLink>
      <nav class="site-nav">
        <RouterLink to="/" :class="{ active: section === 'home' }">{{ t('nav.home') }}</RouterLink>
        <RouterLink to="/console" :class="{ active: section === 'console' }">{{ t('nav.console') }}</RouterLink>
        <RouterLink to="/about" :class="{ active: section === 'about' }">{{ t('nav.about') }}</RouterLink>
      </nav>
      <span class="spacer" />
      <button
        type="button"
        class="icon-button"
        :title="theme === 'dark' ? t('nav.lightMode') : t('nav.darkMode')"
        :aria-label="theme === 'dark' ? t('nav.lightMode') : t('nav.darkMode')"
        @click="setTheme(theme === 'dark' ? 'light' : 'dark')"
      >
        <AppIcon :name="theme === 'dark' ? 'sun' : 'moon'" />
      </button>
      <LocaleSelect />
      <el-dropdown v-if="session" trigger="click" @command="onAccountCommand">
        <button type="button" class="account-button" :aria-label="t('nav.menu')">
          <span class="avatar">{{ (session.display_name || session.user).slice(0, 1).toUpperCase() }}</span>
          <span class="account-name">{{ session.display_name || session.user }}</span>
        </button>
        <template #dropdown>
          <el-dropdown-menu>
            <el-dropdown-item command="account">{{ t('nav.account') }}</el-dropdown-item>
            <el-dropdown-item command="logout" divided>{{ t('nav.logout') }}</el-dropdown-item>
          </el-dropdown-menu>
        </template>
      </el-dropdown>
      <el-button v-else-if="route.name !== 'login'" type="primary" size="small" @click="router.push({ name: 'login' })">
        {{ t('nav.login') }}
      </el-button>
    </header>
    <RouterView />
  </el-config-provider>
</template>
