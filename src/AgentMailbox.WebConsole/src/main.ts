import 'element-plus/dist/index.css'
import 'element-plus/theme-chalk/dark/css-vars.css'
import './style.css'

import {
  ElAlert,
  ElBadge,
  ElBreadcrumb,
  ElBreadcrumbItem,
  ElButton,
  ElCheckbox,
  ElCard,
  ElConfigProvider,
  ElDescriptions,
  ElDescriptionsItem,
  ElDialog,
  ElDropdown,
  ElDropdownItem,
  ElDropdownMenu,
  ElEmpty,
  ElForm,
  ElFormItem,
  ElInput,
  ElInputNumber,
  ElLoading,
  ElMenu,
  ElMenuItem,
  ElMenuItemGroup,
  ElOption,
  ElPagination,
  ElRadio,
  ElRadioButton,
  ElRadioGroup,
  ElSelect,
  ElSwitch,
  ElTabPane,
  ElTable,
  ElTableColumn,
  ElTabs,
  ElTag,
} from 'element-plus'
import { createApp } from 'vue'

import { api } from './api'
import App from './App.vue'
import { i18n, setLocale } from './i18n'
import { router } from './router'
import { setSession } from './session'
import { applyTheme, theme } from './theme'
import { confirmPassword } from './views/confirm'

api.onConfirmationRequired = confirmPassword

api.onUnauthorized = () => {
  setSession(null)
  void router.push({ name: 'login', query: { next: router.currentRoute.value.fullPath } })
}

// Sets the lang attribute of the page to the detected language, and the class of the detected theme.
setLocale(i18n.global.locale.value)
applyTheme(theme.value)

// Only the components that the console uses are registered, so that the bundle omits the others.
const components = [
  ElAlert,
  ElBadge,
  ElBreadcrumb,
  ElBreadcrumbItem,
  ElButton,
  ElCheckbox,
  ElCard,
  ElConfigProvider,
  ElDescriptions,
  ElDescriptionsItem,
  ElDialog,
  ElDropdown,
  ElDropdownItem,
  ElDropdownMenu,
  ElEmpty,
  ElForm,
  ElFormItem,
  ElInput,
  ElInputNumber,
  ElLoading,
  ElMenu,
  ElMenuItem,
  ElMenuItemGroup,
  ElOption,
  ElPagination,
  // ElRadio installs ElRadioButton and ElRadioGroup, whose own install does nothing.
  ElRadio,
  ElRadioButton,
  ElRadioGroup,
  ElSelect,
  ElSwitch,
  ElTabPane,
  ElTable,
  ElTableColumn,
  ElTabs,
  ElTag,
]

const app = createApp(App).use(router).use(i18n)
for (const component of components) {
  app.use(component)
}
app.mount('#app')
