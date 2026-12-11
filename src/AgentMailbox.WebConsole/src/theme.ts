import { ref } from 'vue'

/** The color scheme of the console. */
export type Theme = 'light' | 'dark'

/** The key of the chosen theme in localStorage. */
export const themeStorageKey = 'mailbox.theme'

/** Returns the stored theme if valid, otherwise the preference of the system. */
export function detectTheme(stored: string | null, systemDark: boolean): Theme {
  if (stored === 'light' || stored === 'dark') {
    return stored
  }
  return systemDark ? 'dark' : 'light'
}

function storedTheme(): string | null {
  try {
    return globalThis.window?.localStorage.getItem(themeStorageKey) ?? null
  } catch {
    return null
  }
}

function systemPrefersDark(): boolean {
  return globalThis.window?.matchMedia?.('(prefers-color-scheme: dark)').matches ?? false
}

/** The current theme. */
export const theme = ref<Theme>(detectTheme(storedTheme(), systemPrefersDark()))

/** Applies the theme to the page: Element Plus switches its colors by the dark class of the root element. */
export function applyTheme(value: Theme): void {
  theme.value = value
  globalThis.document?.documentElement.classList.toggle('dark', value === 'dark')
}

/** Switches the theme and stores the choice. */
export function setTheme(value: Theme): void {
  applyTheme(value)
  try {
    globalThis.window?.localStorage.setItem(themeStorageKey, value)
  } catch {
    // The choice then lasts for this page only.
  }
}
