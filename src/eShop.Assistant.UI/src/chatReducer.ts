export type Decision = 'allowed' | 'denied' | 'approved'
export type Layer = 'host' | 'approval'

export interface PendingApproval {
  approvalId: string
  tool: string
  arguments: Record<string, unknown>
  expiresAt: string
  preview?: ApprovalPreview | null
}

/** What the host read before it asked (ApprovalPreview in ChatEvents.cs). `data` comes from a tool: untrusted. */
export interface ApprovalPreview {
  tool: string
  ok: boolean
  data: unknown
  note: string | null
}

/** The events of `POST /api/chat`, as the host serializes them (src/eShop.Assistant/Chat/ChatEvents.cs). */
export type ChatEvent =
  | { type: 'text'; delta: string }
  | {
      type: 'tool_call'
      id: string
      name: string
      arguments: Record<string, unknown>
      decision: Decision
      layer: Layer | null
    }
  | ({ type: 'confirm_required' } & PendingApproval)
  | { type: 'tool_result'; id: string; ok: boolean; text: string }
  | { type: 'limit_reached'; limit: string }
  | { type: 'error'; message: string }
  | { type: 'done' }

export type ChatAction =
  | ChatEvent
  | { type: 'user_message'; text: string }
  | { type: 'approval_sent'; approvalId: string; approve?: boolean }
  | { type: 'dismiss_banner' }

export interface Message {
  role: 'user' | 'assistant'
  text: string
}

export interface ToolResult {
  ok: boolean
  text: string
}

/** Where something happened in the conversation: after `after` messages, ordered by `seq` among tool activity. */
export interface Position {
  after: number
  seq: number
}

export type ConfirmationOutcome = 'approved' | 'rejected' | 'expired' | 'closed'

export interface Confirmation extends PendingApproval, Position {
  /** Null while the card waits for an answer. */
  outcome: ConfirmationOutcome | null
}

export interface TraceEntry extends Position {
  id: string
  name: string
  arguments: Record<string, unknown>
  decision: Decision
  layer: Layer | null
  /** `ok` and `result` are those of the last result; null until one arrives. */
  ok: boolean | null
  result: string | null
  /** A confirmed call has two: the server's question, then the outcome. */
  results: ToolResult[]
}

export interface Banner {
  kind: 'limit' | 'error'
  text: string
}

export interface ChatState {
  messages: Message[]
  trace: TraceEntry[]
  pending: PendingApproval | null
  /** Every confirmation asked so far, so that an answered one stays in the conversation. */
  confirmations: Confirmation[]
  banner: Banner | null
  busy: boolean
  /** A tool call came after the last text, so the next text starts a new message. */
  afterToolCall: boolean
}

export const initialChatState: ChatState = {
  messages: [],
  trace: [],
  pending: null,
  confirmations: [],
  banner: null,
  busy: false,
  afterToolCall: false,
}

const position = (state: ChatState): Position => ({
  after: state.messages.length,
  seq: state.trace.length + state.confirmations.length,
})

/** Gives the waiting confirmation its outcome; one that has an outcome keeps it. */
const settle = (confirmations: Confirmation[], outcome: ConfirmationOutcome) =>
  confirmations.map((c) => (c.outcome ? c : { ...c, outcome }))

/** A denial without our answer is an expiry only if the card's time is up. */
const inferOutcome = ({ expiresAt }: Confirmation, decision: Decision): ConfirmationOutcome =>
  decision !== 'denied' ? 'approved' : Date.parse(expiresAt) <= Date.now() ? 'expired' : 'closed'

export function chatReducer(state: ChatState, action: ChatAction): ChatState {
  switch (action.type) {
    case 'user_message':
      return {
        ...state,
        messages: [...state.messages, { role: 'user', text: action.text }],
        banner: null,
        busy: true,
        afterToolCall: false,
      }

    case 'text': {
      const last = state.messages.at(-1)
      const messages: Message[] =
        last?.role === 'assistant' && !state.afterToolCall
          ? [...state.messages.slice(0, -1), { role: 'assistant', text: last.text + action.delta }]
          : [...state.messages, { role: 'assistant', text: action.delta }]
      return { ...state, messages, afterToolCall: false }
    }

    case 'tool_call': {
      const { id, name, arguments: args, decision, layer } = action
      const entry = { id, name, arguments: args, decision, layer, ok: null, result: null, results: [], ...position(state) }
      // The host has decided, so the card is stale (it may have expired without an answer).
      const decided = state.pending?.tool === name
      return {
        ...state,
        trace: [...state.trace, entry],
        pending: decided ? null : state.pending,
        confirmations: decided
          ? state.confirmations.map((c) => (c.outcome ? c : { ...c, outcome: inferOutcome(c, decision) }))
          : state.confirmations,
        afterToolCall: true,
      }
    }

    case 'tool_result': {
      // The newest entry: a model may reuse a call id in a later turn.
      const index = state.trace.findLastIndex((entry) => entry.id === action.id)
      if (index < 0) return state

      const { ok, text } = action
      const entry = state.trace[index]
      return {
        ...state,
        trace: state.trace.with(index, { ...entry, ok, result: text, results: [...entry.results, { ok, text }] }),
      }
    }

    case 'confirm_required': {
      const { approvalId, tool, arguments: args, expiresAt, preview } = action
      const pending = { approvalId, tool, arguments: args, expiresAt, preview }
      return {
        ...state,
        pending,
        confirmations: [...settle(state.confirmations, 'closed'), { ...pending, ...position(state), outcome: null }],
      }
    }

    case 'approval_sent': {
      // The user's answer wins over what was inferred: the host's tool_call can arrive before the POST returns.
      const outcome = action.approve === undefined ? 'closed' : action.approve ? 'approved' : 'rejected'
      const confirmations = state.confirmations.map((c) =>
        c.approvalId === action.approvalId ? { ...c, outcome: outcome as ConfirmationOutcome } : c,
      )
      return state.pending?.approvalId === action.approvalId
        ? { ...state, confirmations, pending: null, banner: null }
        : { ...state, confirmations }
    }

    case 'dismiss_banner':
      return { ...state, banner: null }

    case 'limit_reached':
      return { ...state, banner: { kind: 'limit', text: action.limit } }

    case 'error':
      return { ...state, banner: { kind: 'error', text: action.message } }

    case 'done':
      return { ...state, busy: false, pending: null, confirmations: settle(state.confirmations, 'closed') }

    default:
      return state
  }
}
