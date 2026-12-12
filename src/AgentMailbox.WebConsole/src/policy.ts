/**
 * The form model of a review policy, see docs/Design.md section 7.2 and docs/Review.md section 3.
 * The hub validates and normalizes every saved policy; this module only converts between the form and the JSON text.
 */

export type ReviewMode = 'auto' | 'review'

/** The fields of a rule condition, in the order of the form columns. */
export const matchFields = ['from_machine', 'from_agent', 'to_agent', 'kind', 'op'] as const

export type MatchField = (typeof matchFields)[number]

/** A rule of the form. An empty field matches every value. */
export interface RuleForm {
  match: Record<MatchField, string>
  policy: ReviewMode
}

export interface PolicySetForm {
  default: ReviewMode
  rules: RuleForm[]
}

export interface PolicyForm {
  outbound: PolicySetForm
  inbound: PolicySetForm
}

export const stages = ['outbound', 'inbound'] as const

export type Stage = (typeof stages)[number]

/** The values of the kind field. */
export const kinds = ['message', 'task', 'result', 'question'] as const

/** The values of the op field. */
export const operations = ['message', 'fs_write'] as const

/**
 * Returns the condition fields that a stage can use. The inbound policy applies only to file writes, which have no
 * recipient agent and no kind, see docs/Review.md section 3.
 */
export function stageFields(stage: Stage): readonly MatchField[] {
  return stage === 'outbound' ? matchFields : ['from_machine', 'from_agent', 'op']
}

/** Returns the values of the op field that a stage can use. */
export function stageOperations(stage: Stage): readonly (typeof operations)[number][] {
  return stage === 'outbound' ? operations : ['fs_write']
}

/** Returns a rule that matches every request and requires review. */
export function newRule(): RuleForm {
  return { match: { from_machine: '', from_agent: '', to_agent: '', kind: '', op: '' }, policy: 'review' }
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function mode(value: unknown, where: string): ReviewMode {
  if (value === undefined) {
    return 'auto'
  }
  if (value === 'auto' || value === 'review') {
    return value
  }
  throw new Error(`${where} must be auto or review.`)
}

function unknownKeys(value: Record<string, unknown>, known: readonly string[], where: string): void {
  const extra = Object.keys(value).filter((key) => !known.includes(key))
  if (extra.length > 0) {
    throw new Error(`${where} contains the unknown field ${extra.join(', ')}.`)
  }
}

function parseSet(value: unknown, where: string): PolicySetForm {
  if (value === undefined) {
    return { default: 'auto', rules: [] }
  }
  if (!isObject(value)) {
    throw new Error(`${where} must be an object.`)
  }
  unknownKeys(value, ['default', 'rules'], where)
  const rules = value.rules ?? []
  if (!Array.isArray(rules)) {
    throw new Error(`${where}.rules must be an array.`)
  }
  return {
    default: mode(value.default, `${where}.default`),
    rules: rules.map((rule: unknown, index) => {
      const at = `${where}.rules[${index}]`
      if (!isObject(rule)) {
        throw new Error(`${at} must be an object.`)
      }
      unknownKeys(rule, ['match', 'policy'], at)
      const match = rule.match ?? {}
      if (!isObject(match)) {
        throw new Error(`${at}.match must be an object.`)
      }
      unknownKeys(match, matchFields, `${at}.match`)
      const form = newRule()
      for (const field of matchFields) {
        const text = match[field]
        if (text !== undefined && text !== null && typeof text !== 'string') {
          throw new Error(`${at}.match.${field} must be a string.`)
        }
        form.match[field] = text ?? ''
      }
      if (rule.policy === undefined) {
        throw new Error(`${at}.policy is required.`)
      }
      form.policy = mode(rule.policy, `${at}.policy`)
      return form
    }),
  }
}

/**
 * Converts policy JSON text to the form model.
 * @throws Error if the text is not JSON or has a structure that the form cannot show.
 */
export function parsePolicy(json: string): PolicyForm {
  const value: unknown = JSON.parse(json)
  if (!isObject(value)) {
    throw new Error('The policy must be an object.')
  }
  unknownKeys(value, stages, 'The policy')
  return { outbound: parseSet(value.outbound, 'outbound'), inbound: parseSet(value.inbound, 'inbound') }
}

/** Converts the form model to policy JSON text. Empty condition fields are omitted, so they match every value. */
export function policyJson(form: PolicyForm): string {
  const set = (value: PolicySetForm) => ({
    default: value.default,
    rules: value.rules.map((rule) => ({
      match: Object.fromEntries(
        matchFields.filter((field) => rule.match[field].trim() !== '').map((field) => [field, rule.match[field].trim()]),
      ),
      policy: rule.policy,
    })),
  })
  return JSON.stringify({ outbound: set(form.outbound), inbound: set(form.inbound) }, null, 2)
}

/** Moves the rule at index by delta positions within the list. Returns false if the move leaves the list. */
export function moveRule(rules: RuleForm[], index: number, delta: number): boolean {
  const target = index + delta
  if (index < 0 || index >= rules.length || target < 0 || target >= rules.length) {
    return false
  }
  const [rule] = rules.splice(index, 1) as [RuleForm]
  rules.splice(target, 0, rule)
  return true
}
