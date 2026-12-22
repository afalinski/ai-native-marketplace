import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, errorText, sendApproval, streamChat, toChatEvent } from './api'

const sse = (...chunks: string[]) =>
  new Response(
    new ReadableStream({
      start(controller) {
        for (const chunk of chunks) controller.enqueue(new TextEncoder().encode(chunk))
        controller.close()
      },
    }),
  )

describe('api', () => {
  const fetchMock = vi.fn()

  beforeEach(() => {
    vi.stubEnv('VITE_ASSISTANT_URL', 'https://assistant.test/')
    vi.stubGlobal('fetch', fetchMock)
  })

  afterEach(() => {
    vi.unstubAllEnvs()
    vi.unstubAllGlobals()
    fetchMock.mockReset()
  })

  it('toChatEvent drops data that is not an object with a known type', () => {
    for (const data of [null, 1, 'done', [], {}, { type: 'heartbeat' }, { type: 'toString' }]) {
      expect(toChatEvent({ type: 'message', data })).toBeNull()
    }

    expect(toChatEvent({ type: 'done', data: { type: 'done' } })).toEqual({ type: 'done' })
  })

  it('streamChat posts the message and reports the events in order', async () => {
    fetchMock.mockResolvedValue(
      sse('event: text\ndata: {"type":"text","del', 'ta":"Hi"}\n\nevent: x\ndata: 1\n\n', 'event: done\ndata: {"type":"done"}\n\n'),
    )
    const events: unknown[] = []

    await streamChat('t', 'conv-1', 'hello', (e) => events.push(e))

    expect(events).toEqual([{ type: 'text', delta: 'Hi' }, { type: 'done' }])
    const [url, init] = fetchMock.mock.calls[0]
    expect(url).toBe('https://assistant.test/api/chat')
    expect(init.headers).toMatchObject({ Authorization: 'Bearer t', 'X-Conversation-Id': 'conv-1' })
    expect(JSON.parse(init.body)).toEqual({ conversationId: 'conv-1', message: 'hello' })
  })

  it.each([
    [401, 'Please log in again.'],
    [429, 'Too many messages, wait a minute.'],
    [500, 'Something went wrong. Please try again.'],
  ])('a %i before the stream is a typed error', async (status, shown) => {
    fetchMock.mockResolvedValue(new Response(null, { status }))

    const error = await streamChat('t', 'c', 'm', () => {}).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).status).toBe(status)
    expect(errorText(error)).toBe(shown)
  })

  it('sendApproval posts the answer', async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }))

    await sendApproval('t', 'a1', false)

    const [url, init] = fetchMock.mock.calls[0]
    expect(url).toBe('https://assistant.test/api/approvals/a1')
    expect(JSON.parse(init.body)).toEqual({ approve: false })
  })
})
