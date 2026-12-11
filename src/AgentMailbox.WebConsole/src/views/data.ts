/** The cutoff choices of the manual cleanup, in days, see docs/Review.md section 8.4. */
export const cleanupPresets = [30, 90, 365] as const

/** The shortest and the longest retention in days that the hub accepts. */
export const minRetentionDays = 7
export const maxRetentionDays = 3650

/** Returns the cutoff time, days before now, in the form that the hub accepts: UTC with an explicit offset. */
export function cutoffBefore(days: number, now: Date = new Date()): string {
  return new Date(now.getTime() - days * 86_400_000).toISOString()
}

/** Returns a size in bytes as a short text with a binary unit, such as 1.5 MiB. */
export function formatBytes(bytes: number): string {
  const units = ['B', 'KiB', 'MiB', 'GiB', 'TiB']
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit++
  }
  return unit === 0 ? `${value} B` : `${value < 10 ? value.toFixed(1) : Math.round(value)} ${units[unit]}`
}
