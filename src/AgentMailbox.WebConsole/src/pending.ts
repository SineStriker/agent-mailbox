import { ref } from 'vue'

import { api } from './api'

/** The number of review items of the machines that the current user owns, shown next to the review entry. */
export const pendingReviews = ref(0)

/** Reloads the number of pending review items. A failure keeps the previous number. */
export async function refreshPendingReviews(): Promise<void> {
  try {
    const machines = await api.machines()
    pendingReviews.value = machines.reduce((sum, machine) => sum + machine.pending_reviews, 0)
  } catch {
    // The number is informational; the review page reports errors.
  }
}
