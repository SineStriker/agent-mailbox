<script setup lang="ts">
import { onMounted, onUnmounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'

import AppIcon from '../components/AppIcon.vue'
import { newMessages, refreshNewMessages } from '../newMessages'
import { pendingReviews, refreshPendingReviews } from '../pending'
import { session } from '../session'

const { t } = useI18n()
const route = useRoute()

/** Narrow windows start with the sidebar collapsed. */
const collapsed = ref(globalThis.window?.matchMedia?.('(max-width: 768px)').matches ?? false)

/** Returns the menu entry of the current page, so that a detail page highlights its section. */
function activeMenu(path: string): string {
  const sections = ['/console/review', '/console/messages', '/console/threads', '/console/agents', '/console/admin/users', '/console/admin/machines', '/console/admin/audit', '/console/admin/data']
  // A machine page belongs to the overview; a page without a menu entry, such as the account, highlights none.
  const overview = path === '/console' || path.startsWith('/console/machines/') ? '/console' : ''
  const section = sections.find((candidate) => path.startsWith(candidate)) ?? overview
  // A conversation belongs to the messages.
  return section === '/console/threads' ? '/console/messages' : section
}

function refreshCounts() {
  void refreshPendingReviews()
  void refreshNewMessages()
}

// The number changes after review actions and on other machines; navigation and a timer keep it current.
watch(() => route.fullPath, refreshCounts)
let timer: ReturnType<typeof setInterval> | undefined
onMounted(() => {
  refreshCounts()
  timer = setInterval(refreshCounts, 30_000)
})
onUnmounted(() => clearInterval(timer))
</script>

<template>
  <div class="console-shell" :class="{ collapsed }">
    <aside class="console-aside">
      <el-menu router :default-active="activeMenu(route.path)" :collapse="collapsed" :collapse-transition="false">
        <el-menu-item-group :title="collapsed ? '' : t('nav.workspace')">
          <el-menu-item index="/console">
            <AppIcon name="overview" />
            <template #title>{{ t('nav.overview') }}</template>
          </el-menu-item>
          <el-menu-item index="/console/review">
            <AppIcon name="review" />
            <template #title>
              <span class="menu-label">{{ t('nav.review') }}</span>
              <span v-if="pendingReviews > 0" class="menu-count">{{ pendingReviews }}</span>
            </template>
          </el-menu-item>
          <el-menu-item index="/console/messages">
            <AppIcon name="messages" />
            <template #title>
              <span class="menu-label">{{ t('nav.messages') }}</span>
              <span v-if="newMessages > 0" class="menu-count">{{ newMessages > 99 ? '99+' : newMessages }}</span>
            </template>
          </el-menu-item>
          <el-menu-item index="/console/agents">
            <AppIcon name="agents" />
            <template #title>{{ t('nav.agents') }}</template>
          </el-menu-item>
        </el-menu-item-group>
        <el-menu-item-group v-if="session?.admin" :title="collapsed ? '' : t('nav.admin')">
          <el-menu-item index="/console/admin/users">
            <AppIcon name="users" />
            <template #title>{{ t('nav.users') }}</template>
          </el-menu-item>
          <el-menu-item index="/console/admin/machines">
            <AppIcon name="machines" />
            <template #title>{{ t('nav.allMachines') }}</template>
          </el-menu-item>
          <el-menu-item index="/console/admin/audit">
            <AppIcon name="audit" />
            <template #title>{{ t('nav.audit') }}</template>
          </el-menu-item>
          <el-menu-item v-if="session?.role === 'root'" index="/console/admin/data">
            <AppIcon name="database" />
            <template #title>{{ t('nav.data') }}</template>
          </el-menu-item>
        </el-menu-item-group>
      </el-menu>
      <button
        type="button"
        class="icon-button collapse-button"
        :title="collapsed ? t('nav.expand') : t('nav.collapse')"
        :aria-label="collapsed ? t('nav.expand') : t('nav.collapse')"
        @click="collapsed = !collapsed"
      >
        <AppIcon :name="collapsed ? 'unfold' : 'fold'" />
      </button>
    </aside>
    <main class="console-main layout-main" :class="{ wide: route.meta.wide }">
      <RouterView />
    </main>
  </div>
</template>
