import { describe, expect, it } from 'vitest'

import { lastPage, listQuery, pageOffset, queryText, readPaging, slicePage } from './paging'

describe('paging', () => {
  it('reads page and size from the query', () => {
    expect(readPaging({ page: '3', size: '50' })).toEqual({ page: 3, size: 50 })
    expect(readPaging({})).toEqual({ page: 1, size: 20 })
  })

  it('replaces invalid values with the defaults', () => {
    expect(readPaging({ page: '0', size: '30' })).toEqual({ page: 1, size: 20 })
    expect(readPaging({ page: '-2', size: 'x' })).toEqual({ page: 1, size: 20 })
    expect(readPaging({ page: '1.5', size: '1000' })).toEqual({ page: 1, size: 20 })
    expect(readPaging({ page: ['4', '5'], size: ['100'] })).toEqual({ page: 4, size: 100 })
  })

  it('omits defaults and empty filters from the query', () => {
    expect(listQuery({ page: 1, size: 20 }, { machine: '', q: '  ' })).toEqual({})
    expect(listQuery({ page: 2, size: 50 }, { machine: ' ws1 ', q: '' })).toEqual({ machine: 'ws1', page: '2', size: '50' })
  })

  it('reads text filters from the query', () => {
    expect(queryText({ q: 'bench' }, 'q')).toBe('bench')
    expect(queryText({}, 'q')).toBe('')
  })

  it('computes the offset and the last page', () => {
    expect(pageOffset({ page: 3, size: 20 })).toBe(40)
    expect(lastPage(0, 20)).toBe(1)
    expect(lastPage(40, 20)).toBe(2)
    expect(lastPage(41, 20)).toBe(3)
  })

  it('slices a local list and shows the last page for a page past the end', () => {
    const items = Array.from({ length: 45 }, (_, i) => i)
    expect(slicePage(items, { page: 1, size: 20 })).toEqual(items.slice(0, 20))
    expect(slicePage(items, { page: 3, size: 20 })).toEqual([40, 41, 42, 43, 44])
    expect(slicePage(items, { page: 9, size: 20 })).toEqual([40, 41, 42, 43, 44])
    expect(slicePage([], { page: 2, size: 20 })).toEqual([])
  })
})
