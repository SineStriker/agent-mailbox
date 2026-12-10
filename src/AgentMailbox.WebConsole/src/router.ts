import { createRouter, createWebHistory } from 'vue-router'

import { loadSession } from './session'
import LoginView from './views/LoginView.vue'
import OverviewView from './views/OverviewView.vue'
import PolicyView from './views/PolicyView.vue'
import ReviewView from './views/ReviewView.vue'

export const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/login', name: 'login', component: LoginView, meta: { public: true } },
    { path: '/', name: 'overview', component: OverviewView },
    { path: '/review', name: 'review', component: ReviewView },
    { path: '/policy/:machine', name: 'policy', component: PolicyView, props: true },
    { path: '/:pathMatch(.*)*', redirect: '/' },
  ],
})

router.beforeEach(async (to) => {
  if (to.meta.public) {
    return true
  }
  const current = await loadSession()
  return current === null ? { name: 'login', query: { next: to.fullPath } } : true
})
