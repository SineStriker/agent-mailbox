import type { UserEntry, UserRole } from '../api'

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

/** Returns the rank of a role: 2 for root, 1 for admin and 0 otherwise. */
export function roleRank(role: UserRole | undefined): number {
  return role === 'root' ? 2 : role === 'admin' ? 1 : 0
}

/**
 * Returns whether the current user may reset the password of, disable, enable or remove the user. The hub requires a strictly
 * higher rank and excludes the current user, see docs/Review.md section 8.1.
 */
export function canManage(myRole: UserRole | undefined, me: string | undefined, user: UserEntry): boolean {
  return user.name !== me && roleRank(myRole) > roleRank(user.role)
}

/** Returns whether the current user may edit the profile of the user: their own profile, or one of a lower rank. */
export function canEditProfile(myRole: UserRole | undefined, me: string | undefined, user: UserEntry): boolean {
  return user.name === me || canManage(myRole, me, user)
}

/** Returns whether the current user may change the role of the user. Only the root may, and never their own role. */
export function canChangeRole(myRole: UserRole | undefined, me: string | undefined, user: UserEntry): boolean {
  return myRole === 'root' && user.name !== me && user.role !== 'root'
}
