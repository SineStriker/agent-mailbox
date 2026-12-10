import { ref } from 'vue'

import { api, type SessionInfo } from './api'

/** The logged-in user, or null. The hub keeps the session in an HttpOnly cookie that scripts cannot read. */
export const session = ref<SessionInfo | null>(null)

let loaded = false

/** Loads the session once per page load. */
export async function loadSession(): Promise<SessionInfo | null> {
  if (!loaded) {
    session.value = await api.session()
    loaded = true
  }
  return session.value
}

/** Records the session returned by a login. */
export function setSession(info: SessionInfo | null): void {
  session.value = info
  loaded = true
}
