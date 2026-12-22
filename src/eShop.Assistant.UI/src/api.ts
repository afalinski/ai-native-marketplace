import type { ChatEvent } from './chatReducer'
import { parseSse, type SseEvent } from './sse'

/** A non-2xx answer. A chat request gets one only before the stream starts. */
export class ApiError extends Error {
  readonly status: number

  constructor(status: number) {
    super(`The assistant answered ${status}.`)
    this.status = status
  }
}

export function errorText(error: unknown): string {
  const status = error instanceof ApiError ? error.status : undefined
  if (status === 401) return 'Please log in again.'
  if (status === 429) return 'Too many messages, wait a minute.'
  return 'Something went wrong. Please try again.'
}

export interface Info {
  mode: 'anthropic' | 'scripted'
  model: string
  role: string
  tools: string[]
  maxMessageChars?: number
}

const eventTypes: Record<ChatEvent['type'], true> = {
  text: true,
  tool_call: true,
  confirm_required: true,
  tool_result: true,
  limit_reached: true,
  error: true,
  done: true,
}

export function toChatEvent({ data }: SseEvent): ChatEvent | null {
  if (typeof data !== 'object' || data === null || !('type' in data)) return null

  const { type } = data
  return typeof type === 'string' && Object.hasOwn(eventTypes, type) ? (data as ChatEvent) : null
}

async function send(token: string, path: string, init: RequestInit = {}): Promise<Response> {
  const base = (import.meta.env.VITE_ASSISTANT_URL ?? '').replace(/\/+$/, '')
  const response = await fetch(`${base}${path}`, {
    ...init,
    headers: { ...init.headers, Authorization: `Bearer ${token}` },
  })
  if (!response.ok) throw new ApiError(response.status)
  return response
}

export async function streamChat(
  token: string,
  conversationId: string,
  message: string,
  onEvent: (event: ChatEvent) => void,
  signal?: AbortSignal,
): Promise<void> {
  const response = await send(token, '/api/chat', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-Conversation-Id': conversationId },
    // The host reads the conversation id from the body.
    body: JSON.stringify({ conversationId, message }),
    signal,
  })

  const reader = response.body!.getReader()
  const decoder = new TextDecoder()
  let buffer = ''

  for (;;) {
    const { done, value } = await reader.read()
    if (done) return

    const { events, rest } = parseSse(decoder.decode(value, { stream: true }), buffer)
    buffer = rest

    for (const sseEvent of events) {
      const event = toChatEvent(sseEvent)
      if (event) onEvent(event)
    }
  }
}

export async function sendApproval(token: string, id: string, approve: boolean): Promise<void> {
  await send(token, `/api/approvals/${encodeURIComponent(id)}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ approve }),
  })
}

export async function getInfo(token: string): Promise<Info> {
  const response = await send(token, '/api/info')
  return (await response.json()) as Info
}
