import { createRouter, createWebHistory } from 'vue-router'

import ConsoleLayout from './layouts/ConsoleLayout.vue'
import { loadSession } from './session'
import AboutView from './views/AboutView.vue'
import AccountView from './views/AccountView.vue'
import AdminAuditView from './views/AdminAuditView.vue'
import AdminDataView from './views/AdminDataView.vue'
import AdminMachinesView from './views/AdminMachinesView.vue'
import AdminUsersView from './views/AdminUsersView.vue'
import AgentsView from './views/AgentsView.vue'
import HomeView from './views/HomeView.vue'
import LoginView from './views/LoginView.vue'
import MachineView from './views/MachineView.vue'
import MessagesView from './views/MessagesView.vue'
import MessageView from './views/MessageView.vue'
import ThreadView from './views/ThreadView.vue'
import OverviewView from './views/OverviewView.vue'
import RegisterView from './views/RegisterView.vue'
import ReviewView from './views/ReviewView.vue'

/** The console paths before the /console prefix, redirected so that bookmarks keep working. */
export const legacyPaths = ['/review', '/policy/:machine', '/machines/:id', '/messages', '/messages/:id', '/account', '/admin/users', '/admin/machines', '/admin/audit']

export const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', name: 'home', component: HomeView, meta: { public: true } },
    { path: '/about', name: 'about', component: AboutView, meta: { public: true } },
    { path: '/login', name: 'login', component: LoginView, meta: { public: true } },
    { path: '/register', name: 'register', component: RegisterView, meta: { public: true } },
    {
      path: '/console',
      component: ConsoleLayout,
      children: [
        { path: '', name: 'overview', component: OverviewView },
        { path: 'review', name: 'review', component: ReviewView },
        // The policy is a tab of the machine page, see docs/Review.md section 8.2.
        { path: 'policy/:machine', name: 'policy', redirect: (to) => ({ name: 'machine', params: { id: to.params.machine }, query: { tab: 'policy' } }) },
        { path: 'machines/:id', name: 'machine', component: MachineView, props: true },
        // The lists of messages and the conversations take the whole width, see docs/Review.md section 8.5.
        { path: 'messages', name: 'messages', component: MessagesView, meta: { wide: true } },
        { path: 'messages/:id', name: 'message', component: MessageView, props: true },
        { path: 'threads/:id', name: 'thread', component: ThreadView, props: true, meta: { wide: true } },
        { path: 'agents', name: 'agents', component: AgentsView },
        { path: 'account', name: 'account', component: AccountView },
        { path: 'admin/users', name: 'admin-users', component: AdminUsersView, meta: { admin: true } },
        { path: 'admin/machines', name: 'admin-machines', component: AdminMachinesView, meta: { admin: true } },
        { path: 'admin/audit', name: 'admin-audit', component: AdminAuditView, meta: { admin: true } },
        { path: 'admin/data', name: 'admin-data', component: AdminDataView, meta: { admin: true, root: true } },
      ],
    },
    ...legacyPaths.map((path) => ({ path, redirect: (to: { fullPath: string }) => '/console' + to.fullPath })),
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
  return (to.meta.admin && !current.admin) || (to.meta.root && current.role !== 'root') ? { name: 'overview' } : true
})
