import { describe, expect, it } from 'vitest'

import { detectTheme } from './theme'

describe('detectTheme', () => {
  it.each(['light', 'dark'] as const)('keeps the stored theme %s', (stored) => {
    expect(detectTheme(stored, true)).toBe(stored)
    expect(detectTheme(stored, false)).toBe(stored)
  })

  it.each([null, '', 'blue', 'DARK'])('follows the system for the stored value %s', (stored) => {
    expect(detectTheme(stored, true)).toBe('dark')
    expect(detectTheme(stored, false)).toBe('light')
  })
})
