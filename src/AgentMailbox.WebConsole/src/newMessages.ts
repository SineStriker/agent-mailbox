import { ref } from 'vue'

import { api } from './api'
import { session } from './session'

/**
 * The number of visible messages newer than the newest message that the user saw on the message page, shown next to the
 * messages entry, see docs/Review.md section 8.5. The newest seen message is kept in the browser for each user.
 */
export const newMessages = ref(0)

const storageKey = () => `mailbox.seen.${session.value?.user ?? ''}`

function seen(): string | null {
  return globalThis.localStorage?.getItem(storageKey()) ?? null
}

/** Records the newest visible message as seen, unless an equal or newer one is recorded. Message identifiers sort by time. */
export function markSeen(id: string | undefined): void {
  if (id === undefined) {
    return
  }
  const current = seen()
  if (current === null || id > current) {
    globalThis.localStorage?.setItem(storageKey(), id)
  }
  newMessages.value = 0
}

/** Records the newest visible message as seen. */
export async function markNewestSeen(): Promise<void> {
  try {
    markSeen((await api.messages({ limit: 1 })).items[0]?.id)
  } catch {
    // The number is informational; the message page reports errors.
  }
}

/** Reloads the number of new messages. Without a recorded message, the newest message is recorded and the number is 0. */
export async function refreshNewMessages(): Promise<void> {
  const current = seen()
  if (current === null) {
    await markNewestSeen()
    return
  }
  try {
    newMessages.value = (await api.messages({ limit: 1, after: current })).total
  } catch {
    // The number is informational; the message page reports errors.
  }
}
