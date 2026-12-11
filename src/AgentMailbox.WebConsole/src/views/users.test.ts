import { describe, expect, it } from 'vitest'

import type { UserEntry } from '../api'
import { canChangeRole, canEditProfile, canManage, filterUsers, userGroups } from './users'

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

describe('permissions', () => {
  const root = user('root', { role: 'root' })
  const admin = user('ada', { role: 'admin' })
  const other = user('otto', { role: 'admin' })
  const plain = user('paul')

  it('lets the root manage administrators and ordinary users, but not the root', () => {
    expect([admin, plain, root].map((u) => canManage('root', 'root', u))).toEqual([true, true, false])
    expect([admin, plain, root].map((u) => canChangeRole('root', 'root', u))).toEqual([true, true, false])
  })

  it('lets an administrator manage ordinary users only, and change no role', () => {
    expect([plain, other, admin, root].map((u) => canManage('admin', 'ada', u))).toEqual([true, false, false, false])
    expect([plain, other, root].map((u) => canChangeRole('admin', 'ada', u))).toEqual([false, false, false])
  })

  it('lets every user edit their own profile, and the profiles of lower ranks', () => {
    expect([admin, plain, other, root].map((u) => canEditProfile('admin', 'ada', u))).toEqual([true, true, false, false])
    expect(canEditProfile('root', 'root', root)).toBe(true)
    expect(canManage(undefined, 'paul', plain)).toBe(false)
  })
})
