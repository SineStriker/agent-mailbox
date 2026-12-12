import { describe, expect, it } from 'vitest'

import { lastThreadPage, pageAt, readThreadPaging, threadQuery } from './threadPaging'

describe('thread paging', () => {
  it('reads a missing or invalid page as the last page', () => {
    expect(readThreadPaging({})).toEqual({ page: null, size: 100 })
    expect(readThreadPaging({ page: '0', size: '7' })).toEqual({ page: null, size: 100 })
    expect(readThreadPaging({ page: '3', size: '50' })).toEqual({ page: 3, size: 50 })
  })

  it('always writes the page, and the size only if it differs from the default', () => {
    expect(threadQuery(1, 100)).toEqual({ page: '1' })
    expect(threadQuery(2, 200)).toEqual({ page: '2', size: '200' })
  })

  it('computes page numbers', () => {
    expect(pageAt(0, 100)).toBe(1)
    expect(pageAt(199, 100)).toBe(2)
    expect(lastThreadPage(0, 100)).toBe(1)
    expect(lastThreadPage(201, 100)).toBe(3)
  })
})
