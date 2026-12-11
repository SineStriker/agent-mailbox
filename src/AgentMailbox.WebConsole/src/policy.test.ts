import { describe, expect, it } from 'vitest'

import { moveRule, newRule, parsePolicy, policyJson } from './policy'

const sample = JSON.stringify({
  outbound: { default: 'auto', rules: [{ match: { from_agent: 'dsh' }, policy: 'review' }] },
  inbound: {
    default: 'review',
    rules: [
      { match: { kind: 'task', from_machine: 'home-bob' }, policy: 'review' },
      { match: { op: 'fs_write' }, policy: 'auto' },
      { match: {}, policy: 'auto' },
    ],
  },
})

describe('parsePolicy', () => {
  it('reads defaults, ordered rules and conditions', () => {
    const form = parsePolicy(sample)

    expect(form.outbound.default).toBe('auto')
    expect(form.inbound.default).toBe('review')
    expect(form.inbound.rules.map((rule) => rule.policy)).toEqual(['review', 'auto', 'auto'])
    expect(form.inbound.rules[0]?.match).toEqual({ from_machine: 'home-bob', from_agent: '', to_agent: '', kind: 'task', op: '' })
  })

  it('fills a missing part or default with auto', () => {
    const form = parsePolicy('{"inbound":{"rules":[]}}')

    expect(form.outbound).toEqual({ default: 'auto', rules: [] })
    expect(form.inbound.default).toBe('auto')
  })

  it.each([
    ['not json', '{'],
    ['an array', '[]'],
    ['an unknown part', '{"sideways":{}}'],
    ['an unknown condition', '{"inbound":{"rules":[{"match":{"size":"1"},"policy":"review"}]}}'],
    ['an invalid mode', '{"outbound":{"default":"maybe"}}'],
    ['a rule without policy', '{"outbound":{"rules":[{"match":{}}]}}'],
    ['a non-string condition', '{"outbound":{"rules":[{"match":{"kind":1},"policy":"auto"}]}}'],
  ])('rejects %s', (_name, json) => {
    expect(() => parsePolicy(json)).toThrow()
  })
})

describe('policyJson', () => {
  it('round-trips through the form and omits empty conditions', () => {
    const json = policyJson(parsePolicy(sample))

    expect(JSON.parse(json)).toEqual(JSON.parse(sample))
    expect(policyJson(parsePolicy(json))).toBe(json)
  })

  it('trims conditions and drops blank ones', () => {
    const form = parsePolicy('{}')
    const rule = newRule()
    rule.match.from_agent = '  dsh '
    rule.match.to_agent = '   '
    form.outbound.rules.push(rule)

    expect(JSON.parse(policyJson(form)).outbound.rules).toEqual([{ match: { from_agent: 'dsh' }, policy: 'review' }])
  })
})

describe('moveRule', () => {
  it('moves a rule and refuses to leave the list', () => {
    const rules = parsePolicy(sample).inbound.rules
    const first = rules[0]

    expect(moveRule(rules, 0, 1)).toBe(true)
    expect(rules[1]).toBe(first)
    expect(moveRule(rules, 0, -1)).toBe(false)
    expect(moveRule(rules, 2, 1)).toBe(false)
    expect(rules[1]).toBe(first)
  })
})
