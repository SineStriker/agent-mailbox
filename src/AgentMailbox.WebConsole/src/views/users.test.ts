import { describe, expect, it } from 'vitest'

import type { UserEntry } from '../api'
import { filterUsers, userGroups } from './users'

function user(name: string, fields: Partial<UserEntry> = {}): UserEntry {
  return { name, role: 'user', created_at: '2026-01-01T00:00:00Z', machines: [], display_name: '', group: '', note: '', enabled: true, ...fields }
}

const users = [
  user('alice', { display_name: 'Alice Liddell', group: 'lab' }),
  user('bob', { group: 'ops', note: 'Owns the GPU machines' }),
  user('carol', { group: 'lab' }),
  user('dave'),
]

describe('userGroups', () => {
  it('returns the non-empty groups sorted and without duplicates', () => {
    expect(userGroups(users)).toEqual(['lab', 'ops'])
    expect(userGroups([])).toEqual([])
  })
})

describe('filterUsers', () => {
  it('returns every user without a keyword or a group', () => {
    expect(filterUsers(users, '  ', '')).toHaveLength(4)
  })

  it('matches the user name, the display name and the note, ignoring case', () => {
    expect(filterUsers(users, 'ALI', '').map((u) => u.name)).toEqual(['alice'])
    expect(filterUsers(users, 'liddell', '').map((u) => u.name)).toEqual(['alice'])
    expect(filterUsers(users, 'gpu', '').map((u) => u.name)).toEqual(['bob'])
  })

  it('restricts the result to the group', () => {
    expect(filterUsers(users, '', 'lab').map((u) => u.name)).toEqual(['alice', 'carol'])
    expect(filterUsers(users, 'carol', 'ops')).toEqual([])
  })
})
