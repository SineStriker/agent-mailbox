import { describe, expect, it } from 'vitest'

import type { MailMessage } from './api'
import { editOf, formatTime, recipients, safeNextPath, sshTagType } from './format'

const message: MailMessage = {
  id: '01JF3ZABCDEFGHJKMNPQRSTVWX',
  thread: '01JF3ZABCDEFGHJKMNPQRSTVWX',
  from: 'claude@ws1',
  to: ['codex@gpu2'],
  cc: ['dsh@gpu2'],
  kind: 'task',
  subject: 'Run the benchmark',
  body: 'Use the full dataset.',
  created_at: '2026-01-01T00:00:00Z',
}

describe('editOf', () => {
  it('returns undefined if nothing changed', () => {
    expect(editOf(message, message.subject, message.body ?? '')).toBeUndefined()
  })

  it('returns only the changed fields', () => {
    expect(editOf(message, 'New subject', message.body ?? '')).toEqual({ subject: 'New subject' })
    expect(editOf(message, message.subject, 'New body')).toEqual({ body: 'New body' })
  })

  it('treats a missing body as empty', () => {
    const { body: _, ...withoutBody } = message
    expect(editOf(withoutBody, message.subject, '')).toBeUndefined()
    expect(editOf(withoutBody, message.subject, 'x')).toEqual({ body: 'x' })
  })
})

describe('recipients', () => {
  it('lists primary recipients first', () => {
    expect(recipients(message)).toEqual(['codex@gpu2', 'dsh@gpu2'])
  })
})

describe('formatTime', () => {
  it('returns invalid input unchanged', () => {
    expect(formatTime('not a time')).toBe('not a time')
  })

  it('formats as YYYY-MM-DD HH:MM with the UTC offset', () => {
    expect(formatTime('2026-03-04T05:06:00Z')).toMatch(/^\d{4}-\d{2}-\d{2} \d{2}:\d{2} [+-]\d{2}:\d{2}$/)
  })

  it.each([
    ['Asia/Tokyo', '2026-03-04 14:06 +09:00'],
    ['America/New_York', '2026-03-04 00:06 -05:00'],
    ['America/New_York', '2026-07-04 01:06 -04:00', '2026-07-04T05:06:00Z'],
    ['Asia/Kolkata', '2026-03-04 10:36 +05:30'],
    ['America/St_Johns', '2026-03-04 01:36 -03:30'],
    ['UTC', '2026-03-04 05:06 +00:00'],
  ])('shows the same instant in %s as %s', (zone, expected, iso = '2026-03-04T05:06:00Z') => {
    // Node applies a change of TZ to later Date calls. The tests run in Node without its type definitions.
    const env = (globalThis as unknown as { process: { env: Record<string, string | undefined> } }).process.env
    const previous = env.TZ
    env.TZ = zone
    try {
      expect(formatTime(iso)).toBe(expected)
    } finally {
      // Assigning undefined would store the string "undefined".
      if (previous === undefined) {
        delete env.TZ
      } else {
        env.TZ = previous
      }
    }
  })
})

describe('safeNextPath', () => {
  it.each(['/', '/review', '/policy/ws1?x=1'])('accepts the local path %s', (path) => {
    expect(safeNextPath(path)).toBe(path)
  })

  it.each(['//evil.example', '/\\evil.example', 'https://evil.example', 'javascript:alert(1)', '', undefined, ['/review'], 42])(
    'rejects %s',
    (next) => {
      expect(safeNextPath(next)).toBe('/console')
    },
  )
})

describe('sshTagType', () => {
  it('marks states that permit more than the relay as danger', () => {
    expect(sshTagType('shell_access')).toBe('danger')
    expect(sshTagType('unrestricted')).toBe('danger')
  })

  it('marks an installed line as success and other states as warning', () => {
    expect(sshTagType('installed')).toBe('success')
    for (const state of ['missing', 'mismatch', 'unverified', 'unknown']) {
      expect(sshTagType(state)).toBe('warning')
    }
  })
})
