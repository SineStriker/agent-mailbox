// Client of the console API specified in docs/Review.md section 8.

/** The header that the hub requires on every request other than GET, as protection against cross-site request forgery. */
export const csrfHeader = 'X-Mailbox-Console'

export type MessageKind = 'message' | 'task' | 'result' | 'question'
export type ReviewStage = 'outbound' | 'inbound'

export interface MailMessage {
  id: string
  thread: string
  in_reply_to?: string
  from: string
  to: string[]
  cc?: string[]
  kind: MessageKind
  subject: string
  body?: string
  created_at: string
}

export interface ReviewEntry {
  item_id: string
  stage: ReviewStage
  machine: string
  message: MailMessage
  created_at: string
}

export interface SessionInfo {
  user: string
  machines: string[]
}

export interface MachineInfo {
  id: string
  online: boolean
  pending_reviews: number
}

export interface MessageEdit {
  subject?: string
  body?: string
}

/** An error response of the API, or a network failure with the code `network`. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    detail: string,
  ) {
    super(detail)
    this.name = 'ApiError'
  }
}

/** The fetch function used by the client. Tests replace it. */
export type Fetch = (input: string, init: RequestInit) => Promise<Response>

/** Calls the console API of the hub that serves the page. */
export class ConsoleApi {
  /** Called when a request fails because the session has ended. */
  onUnauthorized: (() => void) | undefined

  constructor(private readonly fetchImpl: Fetch = (input, init) => fetch(input, init)) {}

  login(user: string, password: string): Promise<SessionInfo> {
    return this.request<SessionInfo>('POST', '/api/login', { user, password }, false)
  }

  logout(): Promise<void> {
    return this.request<void>('POST', '/api/logout')
  }

  /** Returns the current session, or null if no session exists. */
  async session(): Promise<SessionInfo | null> {
    try {
      return await this.request<SessionInfo>('GET', '/api/session', undefined, false)
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) {
        return null
      }
      throw error
    }
  }

  reviewItems(): Promise<ReviewEntry[]> {
    return this.request<ReviewEntry[]>('GET', '/api/review/items')
  }

  approve(itemId: string, edit?: MessageEdit): Promise<void> {
    return this.request<void>('POST', `/api/review/items/${encodeURIComponent(itemId)}/approve`, edit ?? {})
  }

  reject(itemId: string, comment: string): Promise<void> {
    return this.request<void>('POST', `/api/review/items/${encodeURIComponent(itemId)}/reject`, comment === '' ? {} : { comment })
  }

  machines(): Promise<MachineInfo[]> {
    return this.request<MachineInfo[]>('GET', '/api/machines')
  }

  /** Returns the policy of a machine as formatted JSON text. */
  async policy(machine: string): Promise<string> {
    return JSON.stringify(await this.request<unknown>('GET', `/api/machines/${encodeURIComponent(machine)}/policy`), null, 2)
  }

  /** Replaces the policy of a machine and returns the normalized policy as formatted JSON text. */
  async setPolicy(machine: string, json: string): Promise<string> {
    const saved = await this.request<unknown>('PUT', `/api/machines/${encodeURIComponent(machine)}/policy`, json)
    return JSON.stringify(saved, null, 2)
  }

  /**
   * Sends a request and returns the parsed JSON body, or undefined for 204.
   * A string body is sent as is. Any other body is serialized as JSON.
   */
  private async request<T>(method: string, path: string, body?: unknown, reportUnauthorized = true): Promise<T> {
    const headers: Record<string, string> = { Accept: 'application/json' }
    if (method !== 'GET') {
      headers[csrfHeader] = '1'
    }
    const init: RequestInit = { method, headers, credentials: 'same-origin' }
    if (body !== undefined) {
      headers['Content-Type'] = 'application/json'
      init.body = typeof body === 'string' ? body : JSON.stringify(body)
    }

    let response: Response
    try {
      response = await this.fetchImpl(path, init)
    } catch (error) {
      throw new ApiError(0, 'network', error instanceof Error ? error.message : 'The hub is unreachable.')
    }

    if (response.status === 204) {
      return undefined as T
    }

    const text = await response.text()
    if (response.ok) {
      return JSON.parse(text) as T
    }

    let code = 'http_' + response.status
    let detail = response.statusText || `HTTP ${response.status}`
    try {
      const parsed = JSON.parse(text) as { code?: unknown; detail?: unknown }
      if (typeof parsed.code === 'string') {
        code = parsed.code
      }
      if (typeof parsed.detail === 'string') {
        detail = parsed.detail
      }
    } catch {
      // The body is not an API error, for example a proxy error page.
    }

    if (response.status === 401 && reportUnauthorized) {
      this.onUnauthorized?.()
    }
    throw new ApiError(response.status, code, detail)
  }
}

/** The client used by the application. */
export const api = new ConsoleApi()
