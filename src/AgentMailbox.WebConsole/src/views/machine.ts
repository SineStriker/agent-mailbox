/** The tabs of the machine page, see docs/Review.md section 8.2. */
export const machineTabs = ['profile', 'policy', 'visibility'] as const

export type MachineTab = (typeof machineTabs)[number]

/** Returns the tab of the query parameter tab. Unknown values, and the policy tab of a user who does not own the machine, yield the profile tab. */
export function machineTab(value: string, owner: boolean): MachineTab {
  const tab = machineTabs.find((name) => name === value) ?? 'profile'
  return tab === 'policy' && !owner ? 'profile' : tab
}

/** Returns the machines offered as viewers of machine: the known and the chosen machines other than machine itself, sorted and without duplicates. */
export function viewerChoices(machine: string, known: string[], chosen: string[]): string[] {
  return [...new Set([...known, ...chosen])].filter((id) => id !== machine).sort()
}
