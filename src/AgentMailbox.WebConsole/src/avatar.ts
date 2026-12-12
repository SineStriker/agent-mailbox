/**
 * The default avatar palette, see docs/Review.md section 8.5. The hub chooses a random index for each sender address;
 * the colors keep white initials readable in the light and in the dark theme.
 */
export const avatarPalette = ['#5865f2', '#2d8a4e', '#c2410c', '#d6336c', '#7c3aed', '#0e7490', '#b45309', '#4b5563'] as const

/** Returns the color of a palette index. An index outside the palette takes the first color. */
export function avatarColor(index: number | undefined): string {
  return avatarPalette[index ?? 0] ?? avatarPalette[0]
}

/** Returns the initial of the agent name of an address, in upper case: the first character, not the first UTF-16 unit. */
export function avatarInitial(address: string): string {
  const agent = address.split('@')[0] ?? ''
  const first = Array.from(agent)[0] ?? '?'
  return first.toLocaleUpperCase()
}
