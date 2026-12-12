// Client of the console API specified in docs/Review.md sections 8 and 8.1.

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
  /** Whether the user is the root or an administrator. */
  admin: boolean
  /** The role of the user, see docs/Review.md section 8.1. */
  role?: UserRole
  /** The display name of the user, or empty. Absent in the answer of POST /api/login. */
  display_name?: string
}

export interface RecipientEntry {
  address: string
  status: string
  updated_at: string
}

/** A message of GET /api/messages. The list omits the body and the references. */
export interface MessageEntry extends MailMessage {
  submitted_at: string
  recipients: RecipientEntry[]
  refs?: unknown[]
}

/** The appearance of an agent in the console, see docs/Review.md section 8.5. */
export interface AgentAppearance {
  display_name?: string
  /** The index of the avatar color in the palette. */
  color: number
  /** The name of a preset avatar image, or absent for the initial. */
  icon?: string
}

/** An agent of a machine that the user owns, or of any machine for an administrator. */
export interface AgentEntry {
  address: string
  machine: string
  /** Whether the machine of the agent is connected to the hub. */
  online: boolean
  appearance: AgentAppearance
  /** The profile that the daemon reported, absent if the agent has none. */
  profile?: ReportedAgent
  last_active?: string
}

/** A conversation in the list of conversations, see docs/Review.md section 8.5. */
export interface ThreadEntry {
  thread: string
  subject: string
  starter?: string
  messages: number
  last_from: string
  last_appearance: AgentAppearance
  last_submitted_at: string
  last_preview: string
}

/** One page of the visible messages of a conversation, oldest first. */
export interface ThreadView {
  thread: string
  subject: string
  starter?: string
  /** The appearance of each sender of the messages, the previous message and the originals. */
  appearances: Record<string, AgentAppearance>
  messages: MessageEntry[]
  /** The position of the first message of the page among the visible messages. */
  offset: number
  /** The number of visible messages. */
  total: number
  /** The visible message before the page, used for grouping and quotes only. */
  previous?: MessageEntry
  /** The visible messages that a message of the page replies to and that are not on the page. */
  originals: MessageEntry[]
  hidden: number
}

/** The page of a conversation to load: by offset, the page that contains a message, or the last page if both are absent. */
export interface ThreadQuery {
  offset?: number
  limit?: number
  at?: string
}

export interface MessageQuery {
  machine?: string
  q?: string
  offset?: number
  limit?: number
  /** Lists only messages newer than this message. */
  after?: string
}

/** A page of a list that the hub pages: the records of the page and the number of records that match the filters. */
export interface Page<T> {
  items: T[]
  total: number
}

export interface ReportedAgent {
  name: string
  harness?: string
  harness_version?: string
  model?: string
  description?: string
  wake: boolean
  registered_at?: string
  updated_at?: string
  last_active?: string
}

export interface ReportedRoot {
  name: string
  read: string[]
  write: string[]
  allow_remove: boolean
}

/** The reported information of a machine, see docs/Design.md section 4.2. */
export interface MachineDetails {
  id: string
  online: boolean
  reported_at?: string
  daemon_version?: string
  os?: string
  agents: ReportedAgent[]
  roots: ReportedRoot[]
  viewers: string[]
  owner: boolean
}

/** The roles of hub users, from the highest rank to the lowest, see docs/Review.md section 8.1. */
export type UserRole = 'root' | 'admin' | 'user'

export interface UserEntry {
  name: string
  role: UserRole
  created_at: string
  machines: string[]
  display_name: string
  group: string
  note: string
  enabled: boolean
}

/** The fields of a user that an administrator edits with PUT /api/admin/users/{name}. */
export interface UserProfile {
  display_name: string
  group: string
  note: string
}

/** The response of GET /api/register. */
export interface RegistrationStatus {
  /** Whether registration is possible. */
  open: boolean
  /** Whether the hub has no users, in which case the registered user becomes an administrator. */
  first: boolean
}

/** The settings of the hub in GET and PUT /api/admin/settings. */
export interface HubSettings {
  /** Whether registration is allowed if the hub has users. */
  registration: boolean
}

export interface AdminMachineEntry {
  id: string
  online: boolean
  created_at: string
  owners: string[]
  pending_reviews: number
  /** The state of the relay line in authorized_keys, absent for a machine registered with a token. */
  ssh?: string
}

/** The credential of a machine, returned once. */
export interface MachineCredential {
  token?: string
  authorized_key?: string
}

export interface AuditEntry {
  id: number
  at: string
  source: string
  agent: string
  target: string
  root: string
  operation: string
  path: string
  result: string
  sha256?: string
  previous_sha256?: string
  destination?: string
  write_id?: string
}

/** The response of GET /api/admin/data, see docs/Review.md section 8.4. */
export interface DataSummary {
  messages: number
  audit_records: number
  file_writes: number
  database_bytes: number
  /** Absent if messages are not removed automatically. */
  message_retention_days?: number
  /** Absent if operation records are not removed automatically. */
  audit_retention_days?: number
}

/** The numbers of records that a cleanup removes or removed. */
export interface CleanupCounts {
  messages: number
  audit_records: number
  file_writes: number
}

export interface AuditQuery {
  machine?: string
  agent?: string
  operation?: string
  offset?: number
  limit?: number
}

export interface MachineInfo {
  id: string
  online: boolean
  pending_reviews: number
}

/** The lifetimes that a login may choose, see docs/Review.md section 8.1. */
export const sessionLifetimes = ['1d', '7d', '30d', 'never'] as const

export type SessionLifetime = (typeof sessionLifetimes)[number]

/** The error code of a sensitive action whose password was not entered within the last 15 minutes. */
export const confirmationRequired = 'confirmation_required'

/** A login session of the current user. */
export interface SessionEntry {
  id: string
  created_at: string
  last_seen: string
  /** Absent for a session without an end. */
  expires_at?: string
  client: string
  current: boolean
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

  /**
   * Called when a sensitive action requires the password again. Resolves to true after the password was
   * confirmed with confirm(), in which case the request is sent once more.
   */
  onConfirmationRequired: (() => Promise<boolean>) | undefined

  constructor(private readonly fetchImpl: Fetch = (input, init) => fetch(input, init)) {}

  login(user: string, password: string, lifetime?: SessionLifetime): Promise<SessionInfo> {
    const body = lifetime === undefined ? { user, password } : { user, password, lifetime }
    return this.request<SessionInfo>('POST', '/api/login', body, false)
  }

  /** Confirms the password in the current session, which allows sensitive actions for 15 minutes. */
  confirm(password: string): Promise<void> {
    // A wrong password returns 401, which does not mean that the session has ended.
    return this.request<void>('POST', '/api/confirm', { password }, false, false)
  }

  sessions(): Promise<SessionEntry[]> {
    return this.request<SessionEntry[]>('GET', '/api/sessions')
  }

  removeSession(id: string): Promise<void> {
    return this.request<void>('POST', `/api/sessions/${encodeURIComponent(id)}/remove`)
  }

  registration(): Promise<RegistrationStatus> {
    return this.request<RegistrationStatus>('GET', '/api/register', undefined, false)
  }

  /** Registers a user. The hub creates no session; the user logs in afterwards. */
  register(name: string, password: string): Promise<{ admin: boolean }> {
    return this.request<{ admin: boolean }>('POST', '/api/register', { name, password }, false)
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

  /** Approves an item. An item cannot be edited, therefore the request has no body, see docs/Review.md section 8. */
  approve(itemId: string): Promise<void> {
    return this.request<void>('POST', `/api/review/items/${encodeURIComponent(itemId)}/approve`)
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

  machineDetails(id: string): Promise<MachineDetails> {
    return this.request<MachineDetails>('GET', `/api/machines/${encodeURIComponent(id)}/info`)
  }

  /** Replaces the machines that may see the machine. Returns the saved list. */
  setViewers(id: string, viewers: string[]): Promise<string[]> {
    return this.request<string[]>('PUT', `/api/machines/${encodeURIComponent(id)}/viewers`, { viewers })
  }

  messages(query: MessageQuery = {}): Promise<Page<MessageEntry>> {
    return this.request<Page<MessageEntry>>('GET', '/api/messages' + queryString(query))
  }

  message(id: string): Promise<MessageEntry> {
    return this.request<MessageEntry>('GET', `/api/messages/${encodeURIComponent(id)}`)
  }

  threads(query: MessageQuery = {}): Promise<Page<ThreadEntry>> {
    return this.request<Page<ThreadEntry>>('GET', '/api/threads' + queryString(query))
  }

  thread(id: string, query: ThreadQuery = {}): Promise<ThreadView> {
    return this.request<ThreadView>('GET', `/api/threads/${encodeURIComponent(id)}` + queryString(query))
  }

  agents(machine?: string): Promise<AgentEntry[]> {
    return this.request<AgentEntry[]>('GET', '/api/agents' + queryString({ machine }))
  }

  setAppearance(address: string, appearance: AgentAppearance): Promise<AgentAppearance> {
    return this.request<AgentAppearance>('PUT', `/api/agents/${encodeURIComponent(address)}`, {
      display_name: appearance.display_name ?? null,
      color: appearance.color,
      icon: appearance.icon ?? null,
    })
  }

  /** Changes the password of the current user. The hub then ends every session of the user. */
  changePassword(password: string, newPassword: string): Promise<void> {
    return this.request<void>('POST', '/api/password', { password, new_password: newPassword })
  }

  users(): Promise<UserEntry[]> {
    return this.request<UserEntry[]>('GET', '/api/admin/users')
  }

  addUser(name: string, newPassword: string, password: string): Promise<void> {
    return this.request<void>('POST', '/api/admin/users', { name, new_password: newPassword, password })
  }

  resetPassword(name: string, newPassword: string, password: string): Promise<void> {
    return this.request<void>('POST', `/api/admin/users/${encodeURIComponent(name)}/password`, { new_password: newPassword, password })
  }

  removeUser(name: string, password: string): Promise<void> {
    return this.request<void>('POST', `/api/admin/users/${encodeURIComponent(name)}/remove`, { password })
  }

  setUserProfile(name: string, profile: UserProfile, password: string): Promise<UserEntry> {
    return this.request<UserEntry>('PUT', `/api/admin/users/${encodeURIComponent(name)}`, { ...profile, password })
  }

  setUserRole(name: string, role: UserRole, password: string): Promise<UserEntry> {
    return this.request<UserEntry>('POST', `/api/admin/users/${encodeURIComponent(name)}/role`, { role, password })
  }

  setUserEnabled(name: string, enabled: boolean, password: string): Promise<UserEntry> {
    return this.request<UserEntry>('POST', `/api/admin/users/${encodeURIComponent(name)}/enabled`, { enabled, password })
  }

  /** Changes the display name of the current user. */
  setDisplayName(displayName: string): Promise<{ display_name: string }> {
    return this.request<{ display_name: string }>('PUT', '/api/profile', { display_name: displayName })
  }

  dataSummary(): Promise<DataSummary> {
    return this.request<DataSummary>('GET', '/api/admin/data')
  }

  /** Returns the numbers of records that a cleanup before the time would remove. */
  previewCleanup(before: string): Promise<CleanupCounts> {
    return this.request<CleanupCounts>('GET', '/api/admin/data/cleanup' + queryString({ before }))
  }

  cleanup(before: string, messages: boolean, audit: boolean, password: string): Promise<CleanupCounts> {
    return this.request<CleanupCounts>('POST', '/api/admin/data/cleanup', { before, messages, audit, password })
  }

  /** Replaces the retention settings. null disables the automatic cleanup of a category. */
  setRetention(messageDays: number | null, auditDays: number | null, password: string): Promise<DataSummary> {
    return this.request<DataSummary>('PUT', '/api/admin/data/retention', {
      message_retention_days: messageDays,
      audit_retention_days: auditDays,
      password,
    })
  }

  vacuum(password: string): Promise<DataSummary> {
    return this.request<DataSummary>('POST', '/api/admin/data/vacuum', { password })
  }

  settings(): Promise<HubSettings> {
    return this.request<HubSettings>('GET', '/api/admin/settings')
  }

  setSettings(settings: HubSettings, password: string): Promise<HubSettings> {
    return this.request<HubSettings>('PUT', '/api/admin/settings', { ...settings, password })
  }

  allMachines(): Promise<AdminMachineEntry[]> {
    return this.request<AdminMachineEntry[]>('GET', '/api/admin/machines')
  }

  /** Registers a machine. An SSH public key yields a line of authorized_keys instead of a token. */
  addMachine(id: string, password: string, sshKey?: string): Promise<MachineCredential> {
    const body = sshKey ? { id, ssh_key: sshKey, password } : { id, password }
    return this.request<MachineCredential>('POST', '/api/admin/machines', body)
  }

  replaceToken(id: string, password: string): Promise<MachineCredential> {
    return this.request<MachineCredential>('POST', `/api/admin/machines/${encodeURIComponent(id)}/token`, { password })
  }

  removeMachine(id: string, password: string): Promise<void> {
    return this.request<void>('POST', `/api/admin/machines/${encodeURIComponent(id)}/remove`, { password })
  }

  addOwner(machine: string, user: string, password: string): Promise<void> {
    return this.request<void>('POST', `/api/admin/machines/${encodeURIComponent(machine)}/owners`, { user, password })
  }

  removeOwner(machine: string, user: string, password: string): Promise<void> {
    return this.request<void>('POST', `/api/admin/machines/${encodeURIComponent(machine)}/owners/${encodeURIComponent(user)}/remove`, { password })
  }

  audit(query: AuditQuery = {}): Promise<Page<AuditEntry>> {
    return this.request<Page<AuditEntry>>('GET', '/api/admin/audit' + queryString(query))
  }

  /**
   * Sends a request and returns the parsed JSON body, or undefined for 204.
   * A string body is sent as is. Any other body is serialized as JSON.
   */
  private async request<T>(method: string, path: string, body?: unknown, reportUnauthorized = true, confirmAndRetry = true): Promise<T> {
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
    if (response.status === 403 && code === confirmationRequired && confirmAndRetry && this.onConfirmationRequired) {
      if (await this.onConfirmationRequired()) {
        return this.request<T>(method, path, body, reportUnauthorized, false)
      }
    }
    throw new ApiError(response.status, code, detail)
  }
}

/** Returns the query string of the defined, non-empty parameters, or an empty string. */
export function queryString(query: object): string {
  const parameters = new URLSearchParams()
  for (const [name, value] of Object.entries(query)) {
    if (value !== undefined && value !== '') {
      parameters.set(name, String(value))
    }
  }
  const text = parameters.toString()
  return text === '' ? '' : '?' + text
}

/** The client used by the application. */
export const api = new ConsoleApi()
