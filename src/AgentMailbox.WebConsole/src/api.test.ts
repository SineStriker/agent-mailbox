import { describe, expect, it, vi } from 'vitest'

import { ApiError, ConsoleApi, csrfHeader, queryString } from './api'

interface Call {
  path: string
  init: RequestInit
}

/** Returns a client whose fetch records the calls and answers with the given responses in order. */
function client(...responses: Response[]) {
  const calls: Call[] = []
  const api = new ConsoleApi(async (path, init) => {
    calls.push({ path, init })
    const response = responses.shift()
    if (!response) {
      throw new TypeError('Failed to fetch')
    }
    return response
  })
  return { api, calls }
}

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const headers = (call: Call | undefined) => (call?.init.headers ?? {}) as Record<string, string>

describe('ConsoleApi', () => {
  it('sends the CSRF header on requests other than GET only', async () => {
    const { api, calls } = client(json([]), new Response(null, { status: 204 }))

    await api.reviewItems()
    await api.approve('01JF3ZABCDEFGHJKMNPQRSTVWX')

    expect(headers(calls[0])[csrfHeader]).toBeUndefined()
    expect(headers(calls[1])[csrfHeader]).toBe('1')
    expect(calls[1]?.init.method).toBe('POST')
  })

  it('sends credentials only to the same origin', async () => {
    const { api, calls } = client(json([]))

    await api.machines()

    expect(calls[0]?.init.credentials).toBe('same-origin')
  })

  it('sends the login as JSON', async () => {
    const { api, calls } = client(json({ user: 'alice', machines: ['ws1'] }))

    expect(await api.login('alice', 'secret')).toEqual({ user: 'alice', machines: ['ws1'] })
    expect(calls[0]?.path).toBe('/api/login')
    expect(JSON.parse(calls[0]?.init.body as string)).toEqual({ user: 'alice', password: 'secret' })
  })

  it('sends only the edited fields when approving', async () => {
    const { api, calls } = client(new Response(null, { status: 204 }))

    await api.approve('id', { subject: 'New' })

    expect(JSON.parse(calls[0]?.init.body as string)).toEqual({ subject: 'New' })
  })

  it('omits an empty rejection comment', async () => {
    const { api, calls } = client(new Response(null, { status: 204 }), new Response(null, { status: 204 }))

    await api.reject('id', '')
    await api.reject('id', 'Too expensive.')

    expect(JSON.parse(calls[0]?.init.body as string)).toEqual({})
    expect(JSON.parse(calls[1]?.init.body as string)).toEqual({ comment: 'Too expensive.' })
  })

  it('escapes identifiers in paths', async () => {
    const { api, calls } = client(new Response(null, { status: 204 }), json({}))

    await api.approve('../machines/ws1/policy')
    await api.policy('a/b')

    expect(calls[0]?.path).toBe('/api/review/items/..%2Fmachines%2Fws1%2Fpolicy/approve')
    expect(calls[1]?.path).toBe('/api/machines/a%2Fb/policy')
  })

  it('sends the policy text unchanged and returns the normalized policy', async () => {
    const { api, calls } = client(json({ outbound: { default: 'auto', rules: [] } }))

    const saved = await api.setPolicy('ws1', '{ "outbound": { "default": "auto" } }')

    expect(calls[0]?.init.method).toBe('PUT')
    expect(calls[0]?.init.body).toBe('{ "outbound": { "default": "auto" } }')
    expect(JSON.parse(saved)).toEqual({ outbound: { default: 'auto', rules: [] } })
  })

  it('reports API errors with their code and detail', async () => {
    const { api } = client(json({ code: 'already_decided', detail: 'Review item x was already decided.' }, 409))

    const error = await api.approve('x').catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect(error).toMatchObject({ status: 409, code: 'already_decided', message: 'Review item x was already decided.' })
  })

  it('reports a non-JSON error body by status', async () => {
    const { api } = client(new Response('<html>Bad Gateway</html>', { status: 502, statusText: 'Bad Gateway' }))

    await expect(api.machines()).rejects.toMatchObject({ status: 502, code: 'http_502' })
  })

  it('reports a network failure', async () => {
    const { api } = client()

    await expect(api.machines()).rejects.toMatchObject({ status: 0, code: 'network' })
  })

  it('reports an ended session to the application', async () => {
    const { api } = client(json({ code: 'unauthorized', detail: 'Not logged in.' }, 401))
    const onUnauthorized = vi.fn()
    api.onUnauthorized = onUnauthorized

    await expect(api.reviewItems()).rejects.toMatchObject({ status: 401 })
    expect(onUnauthorized).toHaveBeenCalledOnce()
  })

  it('returns null for a missing session without reporting it', async () => {
    const { api } = client(json({ code: 'unauthorized', detail: 'Not logged in.' }, 401))
    const onUnauthorized = vi.fn()
    api.onUnauthorized = onUnauthorized

    expect(await api.session()).toBeNull()
    expect(onUnauthorized).not.toHaveBeenCalled()
  })

  it('sends the chosen session lifetime with the login', async () => {
    const { api, calls } = client(json({ user: 'alice', machines: [], admin: false }), json({ user: 'alice', machines: [], admin: false }))

    await api.login('alice', 'pw', 'never')
    await api.login('alice', 'pw')

    expect(JSON.parse(calls[0]?.init.body as string)).toEqual({ user: 'alice', password: 'pw', lifetime: 'never' })
    expect(JSON.parse(calls[1]?.init.body as string)).toEqual({ user: 'alice', password: 'pw' })
  })

  it('asks for the password and retries a sensitive action once', async () => {
    const required = () => json({ code: 'confirmation_required', detail: 'Enter the password again.' }, 403)
    const { api, calls } = client(required(), new Response(null, { status: 204 }))
    const onConfirmationRequired = vi.fn(async () => true)
    api.onConfirmationRequired = onConfirmationRequired

    await api.approve('01JF3ZABCDEFGHJKMNPQRSTVWX')

    expect(onConfirmationRequired).toHaveBeenCalledOnce()
    expect(calls.map((call) => call.path)).toEqual(['/api/review/items/01JF3ZABCDEFGHJKMNPQRSTVWX/approve', '/api/review/items/01JF3ZABCDEFGHJKMNPQRSTVWX/approve'])
  })

  it('does not retry if the confirmation is canceled or required again', async () => {
    const required = () => json({ code: 'confirmation_required', detail: 'Enter the password again.' }, 403)
    const canceled = client(required())
    canceled.api.onConfirmationRequired = async () => false
    await expect(canceled.api.reject('01JF3ZABCDEFGHJKMNPQRSTVWX', '')).rejects.toMatchObject({ code: 'confirmation_required' })
    expect(canceled.calls).toHaveLength(1)

    const repeated = client(required(), required())
    const onConfirmationRequired = vi.fn(async () => true)
    repeated.api.onConfirmationRequired = onConfirmationRequired
    await expect(repeated.api.reject('01JF3ZABCDEFGHJKMNPQRSTVWX', '')).rejects.toMatchObject({ code: 'confirmation_required' })
    expect(onConfirmationRequired).toHaveBeenCalledOnce()
    expect(repeated.calls).toHaveLength(2)
  })

  it('does not report a wrong confirmation password as an ended session', async () => {
    const { api, calls } = client(json({ code: 'unauthorized', detail: 'Wrong password.' }, 401))
    const onUnauthorized = vi.fn()
    api.onUnauthorized = onUnauthorized

    await expect(api.confirm('wrong')).rejects.toMatchObject({ code: 'unauthorized' })
    expect(onUnauthorized).not.toHaveBeenCalled()
    expect(calls[0]?.path).toBe('/api/confirm')
  })

  it('lists and ends sessions', async () => {
    const { api, calls } = client(json([]), new Response(null, { status: 204 }))

    await api.sessions()
    await api.removeSession('0123456789abcdef')

    expect(calls.map((call) => [call.init.method, call.path])).toEqual([
      ['GET', '/api/sessions'],
      ['POST', '/api/sessions/0123456789abcdef/remove'],
    ])
  })

  it('does not report a failed login as an ended session', async () => {
    const { api } = client(json({ code: 'unauthorized', detail: 'Wrong user name or password.' }, 401))
    const onUnauthorized = vi.fn()
    api.onUnauthorized = onUnauthorized

    await expect(api.login('alice', 'wrong')).rejects.toMatchObject({ code: 'unauthorized' })
    expect(onUnauthorized).not.toHaveBeenCalled()
  })

  it('sends message queries without empty parameters', async () => {
    const empty = () => json({ items: [], total: 0 })
    const { api, calls } = client(empty(), empty(), empty())

    await api.messages()
    await api.messages({ machine: 'gpu2', q: '基准 test', offset: 40, limit: 20 })
    await api.audit({ machine: '', agent: 'claude', offset: 0, limit: 50 })

    expect(calls[0]?.path).toBe('/api/messages')
    expect(calls[1]?.path).toBe('/api/messages?machine=gpu2&q=%E5%9F%BA%E5%87%86+test&offset=40&limit=20')
    expect(calls[2]?.path).toBe('/api/admin/audit?agent=claude&offset=0&limit=50')
  })

  it('sends the password of the administrator with every change', async () => {
    const created = new Response(JSON.stringify({ token: 't' }), { status: 201 })
    const { api, calls } = client(created, json({ authorized_key: 'k' }), new Response(null, { status: 204 }))

    expect(await api.addMachine('ws1', 'secret')).toEqual({ token: 't' })
    expect(await api.addMachine('ws2', 'secret', 'ssh-ed25519 AAAA')).toEqual({ authorized_key: 'k' })
    await api.removeOwner('ws1', 'bob', 'secret')

    expect(JSON.parse(calls[0]?.init.body as string)).toEqual({ id: 'ws1', password: 'secret' })
    expect(JSON.parse(calls[1]?.init.body as string)).toEqual({ id: 'ws2', ssh_key: 'ssh-ed25519 AAAA', password: 'secret' })
    expect(calls[2]?.path).toBe('/api/admin/machines/ws1/owners/bob/remove')
    expect(JSON.parse(calls[2]?.init.body as string)).toEqual({ password: 'secret' })
    expect(headers(calls[2])[csrfHeader]).toBe('1')
  })

  it('encodes path segments', async () => {
    const { api, calls } = client(new Response(null, { status: 204 }), json({}))

    await api.removeUser('a/b', 'secret')
    await api.message('../x')

    expect(calls[0]?.path).toBe('/api/admin/users/a%2Fb/remove')
    expect(calls[1]?.path).toBe('/api/messages/..%2Fx')
  })

  it('sends the current and the new password when changing the password', async () => {
    const { api, calls } = client(new Response(null, { status: 204 }))

    await api.changePassword('old-password', 'new-password')

    expect(calls[0]?.path).toBe('/api/password')
    expect(JSON.parse(calls[0]?.init.body as string)).toEqual({ password: 'old-password', new_password: 'new-password' })
  })
})

describe('machine details', () => {
  it('sends the viewers as JSON with PUT', async () => {
    const { api, calls } = client(json(['ws1']))

    expect(await api.setViewers('gpu2', ['ws1'])).toEqual(['ws1'])

    expect(calls[0]?.path).toBe('/api/machines/gpu2/viewers')
    expect(calls[0]?.init.method).toBe('PUT')
    expect(JSON.parse(calls[0]?.init.body as string)).toEqual({ viewers: ['ws1'] })
    expect(headers(calls[0])[csrfHeader]).toBe('1')
  })
})

describe('queryString', () => {
  it('returns an empty string without parameters', () => {
    expect(queryString({ machine: '', before: undefined })).toBe('')
  })
})

describe('registration', () => {
  it('registers with the CSRF header and without reporting an ended session', async () => {
    const { api, calls } = client(json({ code: 'access_denied', detail: 'Registration is not allowed.' }, 403))
    const onUnauthorized = vi.fn()
    api.onUnauthorized = onUnauthorized

    await expect(api.register('bob', 'password-1')).rejects.toMatchObject({ code: 'access_denied' })

    expect(calls[0]?.path).toBe('/api/register')
    expect(calls[0]?.init.method).toBe('POST')
    expect(headers(calls[0])[csrfHeader]).toBe('1')
    expect(JSON.parse(calls[0]?.init.body as string)).toEqual({ name: 'bob', password: 'password-1' })
    expect(onUnauthorized).not.toHaveBeenCalled()
  })

  it('sends the registration setting with the password of the administrator', async () => {
    const { api, calls } = client(json({ registration: true }))

    expect(await api.setSettings({ registration: true }, 'secret')).toEqual({ registration: true })
    expect(calls[0]?.path).toBe('/api/admin/settings')
    expect(calls[0]?.init.method).toBe('PUT')
    expect(JSON.parse(calls[0]?.init.body as string)).toEqual({ registration: true, password: 'secret' })
  })
})
