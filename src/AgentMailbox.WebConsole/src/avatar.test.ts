import { describe, expect, it } from 'vitest'

import { avatarColor, avatarInitial, avatarPalette, avatarPresets, presetUrl } from './avatar'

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

  it('has an SVG file for every preset and a preset for every SVG file', () => {
    const files = Object.keys(import.meta.glob('../public/avatars/*.svg')).map((path) => path.split('/').at(-1))

    expect(files.sort()).toEqual(avatarPresets.map((icon) => `${icon}.svg`).sort())
  })

  it('returns the URL of a preset only', () => {
    expect(presetUrl('claude')).toBe('/avatars/claude.svg')
    expect(presetUrl('../index')).toBeNull()
    expect(presetUrl(undefined)).toBeNull()
  })
})
