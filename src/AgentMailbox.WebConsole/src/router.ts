import { createRouter, createWebHistory } from 'vue-router'

import { loadSession } from './session'
import AccountView from './views/AccountView.vue'
import AdminAuditView from './views/AdminAuditView.vue'
import AdminMachinesView from './views/AdminMachinesView.vue'
import AdminUsersView from './views/AdminUsersView.vue'
import LoginView from './views/LoginView.vue'
import MachineView from './views/MachineView.vue'
import MessagesView from './views/MessagesView.vue'
import MessageView from './views/MessageView.vue'
import OverviewView from './views/OverviewView.vue'
import PolicyView from './views/PolicyView.vue'
import RegisterView from './views/RegisterView.vue'
import ReviewView from './views/ReviewView.vue'

export const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/login', name: 'login', component: LoginView, meta: { public: true } },
    { path: '/register', name: 'register', component: RegisterView, meta: { public: true } },
    { path: '/', name: 'overview', component: OverviewView },
    { path: '/review', name: 'review', component: ReviewView },
    { path: '/policy/:machine', name: 'policy', component: PolicyView, props: true },
    { path: '/machines/:id', name: 'machine', component: MachineView, props: true },
    { path: '/messages', name: 'messages', component: MessagesView },
    { path: '/messages/:id', name: 'message', component: MessageView, props: true },
    { path: '/account', name: 'account', component: AccountView },
    { path: '/admin/users', name: 'admin-users', component: AdminUsersView, meta: { admin: true } },
    { path: '/admin/machines', name: 'admin-machines', component: AdminMachinesView, meta: { admin: true } },
    { path: '/admin/audit', name: 'admin-audit', component: AdminAuditView, meta: { admin: true } },
    { path: '/:pathMatch(.*)*', redirect: '/' },
  ],
})

router.beforeEach(async (to) => {
  if (to.meta.public) {
    return true
  }
  const current = await loadSession()
  if (current === null) {
    return { name: 'login', query: { next: to.fullPath } }
  }
  // The hub enforces the role on every request; the redirect only avoids a page of errors.
  return to.meta.admin && !current.admin ? { name: 'overview' } : true
})
