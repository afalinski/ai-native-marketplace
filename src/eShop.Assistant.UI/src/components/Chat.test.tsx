// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { Chat } from './Chat'

const event = (data: { type: string }) => new TextEncoder().encode(`event: ${data.type}\ndata: ${JSON.stringify(data)}\n\n`)

const info = { mode: 'scripted', model: 'm', role: 'support', tools: [] }

describe('Chat', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('shows the mode, sends a message, asks for confirmation and posts the answer', async () => {
    let stream!: ReadableStreamDefaultController<Uint8Array>
    const fetchMock = vi.fn(async (url: string) => {
      if (url.endsWith('/api/info')) return Response.json(info)
      if (url.endsWith('/api/approvals/a1')) return new Response(null, { status: 204 })
      return new Response(new ReadableStream<Uint8Array>({ start: (c) => void (stream = c) }))
    })
    vi.stubGlobal('fetch', fetchMock)
    render(<Chat token="secret-token" onUnauthorized={() => {}} />)
    expect(await screen.findByText(/Demo mode · scripted/)).toBeTruthy()

    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'cancel 5' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await vi.waitFor(() => expect(stream).toBeDefined())
    stream.enqueue(
      event({
        type: 'confirm_required',
        ...{ approvalId: 'a1', tool: 'cancel_order', arguments: {}, expiresAt: '2999-01-01T00:00:00Z' },
      }),
    )
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel order' }))
    await vi.waitFor(() => expect(screen.queryByRole('button', { name: 'Cancel order' })).toBeNull())
    expect(fetchMock.mock.calls.map(([url]) => url)).toContain('/api/approvals/a1')

    // The stream ends without `done`: the user is told, and can write again.
    stream.close()
    expect((await screen.findByRole('alert')).textContent).toContain('connection closed')
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'again' } })
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Send' }).disabled).toBe(false)
    expect(document.body.textContent).not.toContain('secret-token')
  })

  it('takes the message limit from the host', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Response.json({ ...info, maxMessageChars: 120 })))
    render(<Chat token="t" onUnauthorized={() => {}} />)
    await screen.findByText(/Demo mode · scripted/)

    expect(screen.getByRole<HTMLTextAreaElement>('textbox').maxLength).toBe(120)
  })

  // Sends a message and streams one confirmation card; `approval` answers the POSTs of the answer.
  const askForConfirmation = async (approval: () => Promise<Response>) => {
    let signal: AbortSignal | undefined
    vi.stubGlobal(
      'fetch',
      vi.fn(async (url: string, init: RequestInit) => {
        if (url.endsWith('/api/info')) return Response.json(info)
        if (url.endsWith('/api/approvals/a1')) return approval()
        signal = init.signal ?? undefined
        const card = { approvalId: 'a1', tool: 'cancel_order', arguments: {}, expiresAt: '2999-01-01T00:00:00Z' }
        return new Response(
          new ReadableStream<Uint8Array>({ start: (c) => c.enqueue(event({ type: 'confirm_required', ...card })) }),
        )
      }),
    )
    const view = render(<Chat token="t" onUnauthorized={() => {}} />)
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'cancel 5' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    const yes = await screen.findByRole<HTMLButtonElement>('button', { name: 'Cancel order' })
    return { ...view, yes, signal: () => signal }
  }

  it.each([
    ['a network error', () => Promise.reject(new TypeError('offline'))],
    ['a 500', async () => new Response(null, { status: 500 })],
  ])('lets the user answer again after %s', async (_, failure) => {
    const approval = vi.fn(failure).mockImplementationOnce(failure)
    const { yes } = await askForConfirmation(approval)

    fireEvent.click(yes)
    expect((await screen.findByRole('alert')).textContent).toContain('Please try again')
    await vi.waitFor(() => expect(yes.disabled).toBe(false))
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Keep order' }).disabled).toBe(false)

    approval.mockImplementation(async () => new Response(null, { status: 204 }))
    fireEvent.click(yes)
    await vi.waitFor(() => expect(screen.queryByRole('button', { name: 'Cancel order' })).toBeNull())
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('keeps the card closed after a 404', async () => {
    const { yes } = await askForConfirmation(async () => new Response(null, { status: 404 }))

    fireEvent.click(yes)

    expect((await screen.findByRole('alert')).textContent).toContain('no longer valid')
    expect(yes.disabled).toBe(true)
  })

  it('aborts the stream when it goes away', async () => {
    const { signal, unmount } = await askForConfirmation(async () => new Response(null, { status: 204 }))
    expect(signal()?.aborted).toBe(false)

    unmount()

    expect(signal()?.aborted).toBe(true)
  })

  it('reports an expired session', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(null, { status: 401 })))
    const onUnauthorized = vi.fn()

    render(<Chat token="t" onUnauthorized={onUnauthorized} />)

    await vi.waitFor(() => expect(onUnauthorized).toHaveBeenCalled())
  })
})
