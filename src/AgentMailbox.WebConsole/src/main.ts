import 'element-plus/dist/index.css'
import './style.css'

import {
  ElAlert,
  ElBadge,
  ElBreadcrumb,
  ElBreadcrumbItem,
  ElButton,
  ElCard,
  ElConfigProvider,
  ElDescriptions,
  ElDescriptionsItem,
  ElDialog,
  ElEmpty,
  ElForm,
  ElFormItem,
  ElInput,
  ElLoading,
  ElMenu,
  ElMenuItem,
  ElOption,
  ElPagination,
  ElSelect,
  ElTable,
  ElTableColumn,
  ElTag,
} from 'element-plus'
import { createApp } from 'vue'

import { api } from './api'
import App from './App.vue'
import { i18n, setLocale } from './i18n'
import { router } from './router'
import { setSession } from './session'
import { confirmPassword } from './views/confirm'

api.onConfirmationRequired = confirmPassword

api.onUnauthorized = () => {
  setSession(null)
  void router.push({ name: 'login', query: { next: router.currentRoute.value.fullPath } })
}

// Sets the lang attribute of the page to the detected language.
setLocale(i18n.global.locale.value)

// Only the components that the console uses are registered, so that the bundle omits the others.
const components = [
  ElAlert,
  ElBadge,
  ElBreadcrumb,
  ElBreadcrumbItem,
  ElButton,
  ElCard,
  ElConfigProvider,
  ElDescriptions,
  ElDescriptionsItem,
  ElDialog,
  ElEmpty,
  ElForm,
  ElFormItem,
  ElInput,
  ElLoading,
  ElMenu,
  ElMenuItem,
  ElOption,
  ElPagination,
  ElSelect,
  ElTable,
  ElTableColumn,
  ElTag,
]

const app = createApp(App).use(router).use(i18n)
for (const component of components) {
  app.use(component)
}
app.mount('#app')
