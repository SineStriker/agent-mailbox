import { describe, expect, it } from 'vitest'

import { machineTab, viewerChoices } from './machine'

describe('machineTab', () => {
  it('returns the tab of the query parameter', () => {
    expect(machineTab('visibility', false)).toBe('visibility')
    expect(machineTab('policy', true)).toBe('policy')
  })

  it('returns the profile tab for an unknown value', () => {
    expect(machineTab('', true)).toBe('profile')
    expect(machineTab('roots', true)).toBe('profile')
  })

  it('returns the profile tab for the policy tab of a user who does not own the machine', () => {
    expect(machineTab('policy', false)).toBe('profile')
  })
})

describe('viewerChoices', () => {
  it('merges the known and chosen machines without the machine itself', () => {
    expect(viewerChoices('ws1', ['ws1', 'lab3', 'gpu2'], ['win1', 'lab3'])).toEqual(['gpu2', 'lab3', 'win1'])
  })
})
