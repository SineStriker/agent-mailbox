import { afterEach, describe, expect, it } from 'vitest'

import { ApiError } from '../api'
import { errorText } from '../format'
import { en } from './en'
import { detectLocale, i18n, locales, setLocale, valueLabel } from './index'
import { zhHans } from './zh-Hans'

type Tree = { [key: string]: string | Tree }

/** Returns the dotted keys and the messages of a message tree. */
function flatten(tree: Tree, prefix = ''): Map<string, string> {
  const result = new Map<string, string>()
  for (const [key, value] of Object.entries(tree)) {
    const path = prefix ? `${prefix}.${key}` : key
    if (typeof value === 'string') {
      result.set(path, value)
    } else {
      for (const [inner, message] of flatten(value, path)) {
        result.set(inner, message)
      }
    }
  }
  return result
}

const placeholders = (message: string) => [...new Set([...message.matchAll(/\{(\w+)\}/g)].map((match) => match[1]))].sort()

afterEach(() => setLocale('en'))

describe('messages', () => {
  const english = flatten(en)
  const chinese = flatten(zhHans)

  it('have the same keys in every language', () => {
    expect([...chinese.keys()].sort()).toEqual([...english.keys()].sort())
  })

  it('have the same placeholders in every language', () => {
    for (const [key, message] of english) {
      expect(placeholders(chinese.get(key) ?? ''), key).toEqual(placeholders(message))
    }
  })

  it('use no vue-i18n syntax other than placeholders', () => {
    // { } @ $ | are syntax of vue-i18n; a message with them renders differently from its text.
    for (const [key, message] of [...english, ...chinese]) {
      expect(message.replace(/\{\w+\}/g, ''), key).not.toMatch(/[{}@$|]/)
    }
  })

  it('render every message in every language', () => {
    for (const locale of locales) {
      setLocale(locale.id)
      for (const key of english.keys()) {
        expect(i18n.global.t(key), `${locale.id} ${key}`).not.toBe(key)
      }
    }
  })
})

describe('locales', () => {
  it('are named by language only', () => {
    expect(locales.map((locale) => locale.name)).toEqual(['English', '简体中文'])
    expect(locales.map((locale) => locale.id)).toEqual(['en', 'zh-Hans'])
  })

  it.each([
    [null, ['zh-CN', 'en'], 'zh-Hans'],
    [null, ['zh'], 'zh-Hans'],
    [null, ['en-US'], 'en'],
    [null, ['fr', 'de'], 'en'],
    [null, [], 'en'],
    ['en', ['zh-CN'], 'en'],
    ['zh-Hans', ['en'], 'zh-Hans'],
    ['xx', ['en'], 'en'],
  ])('detects %s with %j as %s', (stored, languages, expected) => {
    expect(detectLocale(stored, languages)).toBe(expected)
  })
})

describe('translated values and errors', () => {
  it('translates known values and keeps unknown values', () => {
    setLocale('zh-Hans')

    expect(valueLabel('status', 'delivered')).toBe('已投递')
    expect(valueLabel('stage', 'outbound')).toBe('出站审核')
    expect(valueLabel('status', 'something_new')).toBe('something_new')
  })

  it('keeps the detail of the hub in English', () => {
    expect(errorText(new ApiError(403, 'access_denied', 'Registration is not allowed.'))).toBe('Registration is not allowed.')
  })

  it('translates a known error code and keeps the detail of the hub', () => {
    setLocale('zh-Hans')

    expect(errorText(new ApiError(403, 'access_denied', 'Registration is not allowed.'))).toBe('无权访问。（Registration is not allowed.）')
    expect(errorText(new ApiError(500, 'something_new', 'Detail.'))).toBe('Detail.')
  })
})
