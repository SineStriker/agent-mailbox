import type { UserEntry } from '../api'

/** Returns the groups of the users, sorted and without duplicates. */
export function userGroups(users: UserEntry[]): string[] {
  return [...new Set(users.map((user) => user.group).filter((group) => group !== ''))].sort()
}

/**
 * Returns the users in the group, or in every group if group is empty, whose user name, display name or note contains the
 * keyword, ignoring case.
 */
export function filterUsers(users: UserEntry[], keyword: string, group: string): UserEntry[] {
  const text = keyword.trim().toLowerCase()
  return users.filter(
    (user) =>
      (group === '' || user.group === group) &&
      (text === '' || [user.name, user.display_name, user.note].some((field) => field.toLowerCase().includes(text))),
  )
}
