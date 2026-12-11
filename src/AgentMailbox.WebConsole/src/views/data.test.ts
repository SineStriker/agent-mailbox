import { describe, expect, it } from 'vitest'

import { cutoffBefore, formatBytes } from './data'

describe('cutoffBefore', () => {
  it('returns UTC with an explicit offset, the given days before now', () => {
    expect(cutoffBefore(30, new Date('2026-12-11T12:00:00Z'))).toBe('2026-11-11T12:00:00.000Z')
  })
})

describe('formatBytes', () => {
  it('uses binary units with one decimal below ten', () => {
    expect(formatBytes(0)).toBe('0 B')
    expect(formatBytes(1023)).toBe('1023 B')
    expect(formatBytes(1536)).toBe('1.5 KiB')
    expect(formatBytes(20 * 1024 * 1024)).toBe('20 MiB')
    expect(formatBytes(3 * 1024 ** 3)).toBe('3.0 GiB')
  })
})
