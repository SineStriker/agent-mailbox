import { createApp } from 'vue'

import { api } from './api'
import App from './App.vue'
import { router } from './router'
import { setSession } from './session'
import './style.css'

api.onUnauthorized = () => {
  setSession(null)
  void router.push({ name: 'login', query: { next: router.currentRoute.value.fullPath } })
}

createApp(App).use(router).mount('#app')
