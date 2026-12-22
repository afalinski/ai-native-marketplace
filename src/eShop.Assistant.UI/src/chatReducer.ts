export type Decision = 'allowed' | 'denied' | 'approved'
export type Layer = 'host' | 'approval'

export interface PendingApproval {
  approvalId: string
  tool: string
  arguments: Record<string, unknown>
  expiresAt: string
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
  | { type: 'approval_sent'; approvalId: string }

export interface Message {
  role: 'user' | 'assistant'
  text: string
}

export interface ToolResult {
  ok: boolean
  text: string
}

export interface TraceEntry {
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
  banner: Banner | null
  busy: boolean
  /** A tool call came after the last text, so the next text starts a new message. */
  afterToolCall: boolean
}

export const initialChatState: ChatState = {
  messages: [],
  trace: [],
  pending: null,
  banner: null,
  busy: false,
  afterToolCall: false,
}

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
      return {
        ...state,
        trace: [...state.trace, { id, name, arguments: args, decision, layer, ok: null, result: null, results: [] }],
        // The host has decided, so the card is stale (it may have expired without an answer).
        pending: state.pending?.tool === name ? null : state.pending,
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
      const { approvalId, tool, arguments: args, expiresAt } = action
      return { ...state, pending: { approvalId, tool, arguments: args, expiresAt } }
    }

    case 'approval_sent':
      return state.pending?.approvalId === action.approvalId ? { ...state, pending: null, banner: null } : state

    case 'limit_reached':
      return { ...state, banner: { kind: 'limit', text: action.limit } }

    case 'error':
      return { ...state, banner: { kind: 'error', text: action.message } }

    case 'done':
      return { ...state, busy: false, pending: null }

    default:
      return state
  }
}
