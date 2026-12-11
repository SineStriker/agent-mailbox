import { describe, expect, it } from 'vitest'

import { lifetimeKey, storedLifetime, storeLifetime } from './lifetime'

function memory(): Storage {
  const values = new Map<string, string>()
  return {
    getItem: (key) => values.get(key) ?? null,
    setItem: (key, value) => void values.set(key, value),
  } as Storage
}

describe('session lifetime choice', () => {
  it('returns the stored choice', () => {
    const storage = memory()
    storeLifetime('never', storage)

    expect(storage.getItem(lifetimeKey)).toBe('never')
    expect(storedLifetime(storage)).toBe('never')
  })

  it('falls back to one day for a missing or unknown value', () => {
    const storage = memory()
    expect(storedLifetime(storage)).toBe('1d')

    storage.setItem(lifetimeKey, '1y')
    expect(storedLifetime(storage)).toBe('1d')
    expect(storedLifetime(undefined)).toBe('1d')
  })
})
