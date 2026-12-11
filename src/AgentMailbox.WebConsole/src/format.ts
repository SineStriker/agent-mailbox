import { ApiError, type MailMessage, type MessageEdit } from './api'
import { i18n } from './i18n'

/**
 * Formats an ISO 8601 time in local time with the UTC offset, as YYYY-MM-DD HH:MM +HH:MM. The offset is shown
 * because the machines of a hub may be in different time zones.
 */
export function formatTime(iso: string): string {
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) {
    return iso
  }
  const pad = (value: number) => String(value).padStart(2, '0')
  const offset = -date.getTimezoneOffset()
  const zone = `${offset < 0 ? '-' : '+'}${pad(Math.floor(Math.abs(offset) / 60))}:${pad(Math.abs(offset) % 60)}`
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())} ${zone}`
}

/** Returns all recipients of a message, primary recipients first. */
export function recipients(message: MailMessage): string[] {
  return [...message.to, ...(message.cc ?? [])]
}

/** Returns the edit that turns the message into the given subject and body, or undefined if nothing changed. */
export function editOf(message: MailMessage, subject: string, body: string): MessageEdit | undefined {
  const edit: MessageEdit = {}
  if (subject !== message.subject) {
    edit.subject = subject
  }
  if (body !== (message.body ?? '')) {
    edit.body = body
  }
  return edit.subject === undefined && edit.body === undefined ? undefined : edit
}

/**
 * Returns a description of an error for display. In a language other than English, an error of the hub with
 * a known code is translated, and the English detail of the hub follows in parentheses.
 */
export function errorText(error: unknown): string {
  const detail = error instanceof Error ? error.message : String(error)
  if (error instanceof ApiError && i18n.global.locale.value !== 'en') {
    const key = `errors.${error.code}`
    if (i18n.global.te(key)) {
      return `${i18n.global.t(key)}（${detail}）`
    }
  }
  return detail
}

/**
 * Returns the page to open after login. Only paths on this origin are accepted, so that a crafted
 * login link cannot redirect to another site.
 */
export function safeNextPath(next: unknown): string {
  return typeof next === 'string' && next.startsWith('/') && !next.startsWith('//') && !next.includes('\\') ? next : '/console'
}

/**
 * Returns the tag type of the state of a relay line in authorized_keys, see docs/Design.md section 10:
 * danger for a line that permits more than the relay, success for an installed line, warning otherwise.
 */
export function sshTagType(state: string): 'success' | 'warning' | 'danger' {
  if (state === 'unrestricted' || state === 'shell_access') {
    return 'danger'
  }
  return state === 'installed' ? 'success' : 'warning'
}
