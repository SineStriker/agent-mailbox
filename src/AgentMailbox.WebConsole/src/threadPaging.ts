import type { LocationQuery, LocationQueryRaw } from 'vue-router'

import { queryText } from './paging'

/** The page sizes of a conversation, see docs/Review.md section 8.5. */
export const threadPageSizes = [50, 100, 200] as const

export const defaultThreadPageSize = 100

/** The page of a conversation in the query: a page number, or null for the last page, and the page size. */
export interface ThreadPaging {
  page: number | null
  size: number
}

/** Reads the page and the page size of a conversation. A missing or invalid page stands for the last page. */
export function readThreadPaging(query: LocationQuery): ThreadPaging {
  const page = Number(queryText(query, 'page'))
  const size = Number(queryText(query, 'size'))
  return {
    page: Number.isInteger(page) && page >= 1 ? page : null,
    size: threadPageSizes.some((allowed) => allowed === size) ? size : defaultThreadPageSize,
  }
}

/** Returns the query of a page of a conversation. The page is always written, because a missing page is the last page. */
export function threadQuery(page: number, size: number): LocationQueryRaw {
  return size === defaultThreadPageSize ? { page: String(page) } : { page: String(page), size: String(size) }
}

/** Returns the page number that contains the message at a position. */
export function pageAt(offset: number, size: number): number {
  return Math.floor(offset / size) + 1
}

/** Returns the number of the last page, which is 1 for an empty conversation. */
export function lastThreadPage(total: number, size: number): number {
  return Math.max(1, Math.ceil(total / size))
}
