import { describe, expect, it } from 'vitest'

import type { MessageEntry } from './api'
import { arrange, firstLine } from './conversation'

let next = 0
function entry(from: string, minutes: number, extra: Partial<MessageEntry> = {}): MessageEntry {
  next += 1
  return {
    id: `M${next}`,
    thread: 'M1',
    from,
    to: [from === 'claude@ws1' ? 'codex@gpu2' : 'claude@ws1'],
    kind: 'message',
    subject: 's',
    body: `body ${next}`,
    created_at: new Date(Date.UTC(2026, 0, 1, 0, minutes)).toISOString(),
    submitted_at: new Date(Date.UTC(2026, 0, 1, 0, minutes)).toISOString(),
    recipients: [],
    ...extra,
  }
}

describe('arrange', () => {
  it('groups consecutive messages of one sender within seven minutes', () => {
    next = 0
    const items = arrange([entry('claude@ws1', 0), entry('claude@ws1', 5), entry('claude@ws1', 13), entry('codex@gpu2', 14)])

    expect(items.map((item) => item.continued)).toEqual([false, true, false, false])
  })

  it('starts a group if the recipients change', () => {
    next = 0
    const items = arrange([entry('claude@ws1', 0), entry('claude@ws1', 1, { cc: ['dsh@gpu2'] })])

    expect(items[1]?.continued).toBe(false)
  })

  it('quotes an original that is not the previous message and starts a group', () => {
    next = 0
    const first = entry('codex@gpu2', 0, { body: '\n  First line\nsecond' })
    const other = entry('claude@ws1', 1)
    const reply = entry('claude@ws1', 2, { in_reply_to: first.id })

    const items = arrange([first, other, reply])

    expect(items[2]?.quote).toEqual({ kind: 'shown', message: first, firstLine: 'First line' })
    expect(items[2]?.continued).toBe(false)
  })

  it('does not quote the previous message', () => {
    next = 0
    const first = entry('codex@gpu2', 0)
    const reply = entry('claude@ws1', 1, { in_reply_to: first.id })

    expect(arrange([first, reply])[1]?.quote).toBeNull()
  })

  it('reports an original that is not on the page', () => {
    next = 0
    const reply = entry('claude@ws1', 0, { in_reply_to: 'HIDDEN' })

    expect(arrange([reply])[0]?.quote).toEqual({ kind: 'missing', id: 'HIDDEN' })
  })

  it('shows only review, rejection and failure statuses once', () => {
    next = 0
    const message = entry('claude@ws1', 0, {
      recipients: [
        { address: 'a@b', status: 'failed', updated_at: '' },
        { address: 'c@d', status: 'read', updated_at: '' },
        { address: 'e@f', status: 'failed', updated_at: '' },
      ],
    })

    expect(arrange([message])[0]?.statuses).toEqual(['failed'])
  })
})

describe('firstLine', () => {
  it('returns the first non-empty line', () => {
    expect(firstLine('\n\n  hello \nworld')).toBe('hello')
    expect(firstLine(undefined)).toBe('')
  })
})
