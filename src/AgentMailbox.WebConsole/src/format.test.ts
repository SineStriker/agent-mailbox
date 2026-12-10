import { describe, expect, it } from 'vitest'

import type { MailMessage } from './api'
import { editOf, formatTime, recipients, safeNextPath } from './format'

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

  it('formats as YYYY-MM-DD HH:MM', () => {
    expect(formatTime('2026-03-04T05:06:00Z')).toMatch(/^\d{4}-\d{2}-\d{2} \d{2}:\d{2}$/)
  })
})

describe('safeNextPath', () => {
  it.each(['/', '/review', '/policy/ws1?x=1'])('accepts the local path %s', (path) => {
    expect(safeNextPath(path)).toBe(path)
  })

  it.each(['//evil.example', '/\\evil.example', 'https://evil.example', 'javascript:alert(1)', '', undefined, ['/review'], 42])(
    'rejects %s',
    (next) => {
      expect(safeNextPath(next)).toBe('/')
    },
  )
})
