import type { MessageEntry } from './api'

/** The longest interval between two messages of one group, see docs/Review.md section 8.5. */
export const groupWindowMs = 7 * 60 * 1000

/** The statuses of a recipient that a message shows. */
const notableStatuses = ['outbound_review', 'rejected', 'failed'] as const

/**
 * The quoted original of a reply: a visible original, on this page or on another, or the identifier of an original that
 * is not visible.
 */
export type Quote = { kind: 'shown'; message: MessageEntry; firstLine: string; onPage: boolean } | { kind: 'missing'; id: string }

/** A message of the conversation page with the way it is shown. */
export interface ConversationItem {
  message: MessageEntry
  /** Whether the message continues the group of the previous message, which hides its avatar and header. */
  continued: boolean
  /** The quoted original, or null if the message is no reply or replies to the previous message. */
  quote: Quote | null
  /** The statuses of the recipients that the message shows, without repetitions. */
  statuses: string[]
}

const recipientKey = (message: MessageEntry) => [...message.to, '|', ...(message.cc ?? [])].join(',')

/** Returns the first non-empty line of a body, or an empty string. */
export function firstLine(body: string | undefined): string {
  return (body ?? '').split(/\r?\n/).find((line) => line.trim() !== '')?.trim() ?? ''
}

/**
 * Arranges one page of a conversation, oldest first, into groups and quotes.
 * @param messages The messages of the page.
 * @param before The visible message before the page, which the first message of the page follows.
 * @param originals The visible originals that are not on the page.
 */
export function arrange(messages: MessageEntry[], before?: MessageEntry, originals: MessageEntry[] = []): ConversationItem[] {
  const onPage = new Set(messages.map((message) => message.id))
  const byId = new Map([...originals, ...(before ? [before] : []), ...messages].map((message) => [message.id, message]))
  return messages.map((message, index) => {
    const previous = index > 0 ? messages[index - 1] : before
    const replyTo = message.in_reply_to ?? null
    // The original is already in view if it is the previous message or the previous message replies to it too.
    const originalInView = replyTo !== null && (replyTo === previous?.id || replyTo === previous?.in_reply_to)
    let quote: Quote | null = null
    if (replyTo !== null && !originalInView) {
      const original = byId.get(replyTo)
      quote = original
        ? { kind: 'shown', message: original, firstLine: firstLine(original.body), onPage: onPage.has(original.id) }
        : { kind: 'missing', id: replyTo }
    }
    const continued =
      previous !== undefined &&
      previous.from === message.from &&
      recipientKey(previous) === recipientKey(message) &&
      quote === null &&
      Date.parse(message.submitted_at) - Date.parse(previous.submitted_at) <= groupWindowMs
    const statuses = [...new Set(message.recipients.map((recipient) => recipient.status))].filter((status) =>
      (notableStatuses as readonly string[]).includes(status),
    )
    return { message, continued, quote, statuses }
  })
}
