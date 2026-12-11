import { sessionLifetimes, type SessionLifetime } from './api'

/** The localStorage key of the lifetime chosen at the last login. The choice is a convenience; the hub enforces the lifetime. */
export const lifetimeKey = 'mailbox.sessionLifetime'

/** The lifetime offered when no valid choice is stored. */
export const defaultLifetime: SessionLifetime = '1d'

/** Returns the stored lifetime, or the default if none or an unknown value is stored. */
export function storedLifetime(storage: Pick<Storage, 'getItem'> | undefined = globalThis.window?.localStorage): SessionLifetime {
  const value = storage?.getItem(lifetimeKey)
  return sessionLifetimes.find((lifetime) => lifetime === value) ?? defaultLifetime
}

/** Stores the lifetime chosen at login. */
export function storeLifetime(lifetime: SessionLifetime, storage: Pick<Storage, 'setItem'> | undefined = globalThis.window?.localStorage): void {
  storage?.setItem(lifetimeKey, lifetime)
}
