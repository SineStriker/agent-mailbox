import elementEn from 'element-plus/es/locale/lang/en'
import elementZhHans from 'element-plus/es/locale/lang/zh-cn'
import { computed } from 'vue'
import { createI18n } from 'vue-i18n'

import { en, type MessageSchema } from './en'
import { zhHans } from './zh-Hans'

/** The languages of the console. The menu shows language names only, never a country or region. */
export const locales = [
  { id: 'en', name: 'English' },
  { id: 'zh-Hans', name: '简体中文' },
] as const

export type Locale = (typeof locales)[number]['id']

/** The key of the chosen language in localStorage. */
export const storageKey = 'mailbox.locale'

const isLocale = (value: unknown): value is Locale => locales.some((locale) => locale.id === value)

/**
 * Returns the language of the console: the stored choice if valid, else Simplified Chinese if the
 * browser prefers any Chinese, else English.
 */
export function detectLocale(stored: string | null, languages: readonly string[]): Locale {
  if (isLocale(stored)) {
    return stored
  }
  return languages.some((language) => language.toLowerCase().startsWith('zh')) ? 'zh-Hans' : 'en'
}

function storedLocale(): string | null {
  try {
    return globalThis.window?.localStorage.getItem(storageKey) ?? null
  } catch {
    return null
  }
}

export const i18n = createI18n<[MessageSchema], Locale, false>({
  legacy: false,
  locale: detectLocale(storedLocale(), globalThis.navigator?.languages ?? []),
  fallbackLocale: 'en',
  messages: { en, 'zh-Hans': zhHans },
})

/** The messages of Element Plus for the current language. */
export const elementLocale = computed(() => (i18n.global.locale.value === 'zh-Hans' ? elementZhHans : elementEn))

/** Switches the language and stores the choice. */
export function setLocale(locale: Locale): void {
  i18n.global.locale.value = locale
  try {
    globalThis.window?.localStorage.setItem(storageKey, locale)
  } catch {
    // The choice then lasts for this page only.
  }
  if (globalThis.document) {
    document.documentElement.lang = locale
  }
}

/** Returns the label of a value from the hub, such as a message kind, or the value itself if no label exists. */
export function valueLabel(group: keyof MessageSchema['values'], value: string): string {
  const key = `values.${group}.${value}`
  return i18n.global.te(key) ? i18n.global.t(key) : value
}
