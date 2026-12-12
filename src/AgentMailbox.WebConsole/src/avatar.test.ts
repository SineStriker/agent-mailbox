import { describe, expect, it } from 'vitest'

import { avatarColor, avatarInitial, avatarPalette } from './avatar'

describe('avatar', () => {
  it('takes the upper-case first character of the agent name', () => {
    expect(avatarInitial('codex@win1')).toBe('C')
    expect(avatarInitial('😀bot@ws1')).toBe('😀')
    expect(avatarInitial('@ws1')).toBe('?')
  })

  it('maps an index to the palette and falls back to the first color', () => {
    expect(avatarColor(2)).toBe(avatarPalette[2])
    expect(avatarColor(99)).toBe(avatarPalette[0])
    expect(avatarColor(undefined)).toBe(avatarPalette[0])
    expect(avatarPalette).toHaveLength(8)
  })
})
