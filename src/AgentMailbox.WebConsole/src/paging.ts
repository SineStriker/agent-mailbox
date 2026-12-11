import type { LocationQuery, LocationQueryRaw } from 'vue-router'

/** The page sizes that a list offers, see docs/Review.md section 8.1. */
export const pageSizes = [20, 50, 100] as const

/** The page size of a list whose address does not specify one. */
export const defaultPageSize = 20

/** A page of a list: the page number, counted from 1, and the number of records per page. */
export interface Paging {
  page: number
  size: number
}

function single(value: LocationQuery[string] | undefined): string | undefined {
  const first = Array.isArray(value) ? value[0] : value
  return typeof first === 'string' ? first : undefined
}

/** Returns the page of the query parameters page and size. Missing or invalid values yield page 1 and the default size. */
export function readPaging(query: LocationQuery): Paging {
  const page = Number(single(query.page))
  const size = Number(single(query.size))
  return {
    page: Number.isInteger(page) && page >= 1 ? page : 1,
    size: pageSizes.some((allowed) => allowed === size) ? size : defaultPageSize,
  }
}

/** Returns the string value of a query parameter, or an empty string. */
export function queryText(query: LocationQuery, name: string): string {
  return single(query[name]) ?? ''
}

/**
 * Returns the query parameters with the given page and filters. Defaults and empty filters are omitted, so that the address of the
 * first page with the default size and no filters carries no parameters.
 */
export function listQuery(paging: Paging, filters: Record<string, string> = {}): LocationQueryRaw {
  const query: LocationQueryRaw = {}
  for (const [name, value] of Object.entries(filters)) {
    if (value.trim() !== '') {
      query[name] = value.trim()
    }
  }
  if (paging.page > 1) {
    query.page = String(paging.page)
  }
  if (paging.size !== defaultPageSize) {
    query.size = String(paging.size)
  }
  return query
}

/** Returns the number of records before the page. */
export function pageOffset(paging: Paging): number {
  return (paging.page - 1) * paging.size
}

/** Returns the number of the last page, at least 1. */
export function lastPage(total: number, size: number): number {
  return Math.max(1, Math.ceil(total / size))
}

/** Returns the records of the page, for a list that the console pages locally. A page past the end shows the last page. */
export function slicePage<T>(items: readonly T[], paging: Paging): T[] {
  const page = Math.min(paging.page, lastPage(items.length, paging.size))
  const start = (page - 1) * paging.size
  return items.slice(start, start + paging.size)
}
