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
    expect(await screen.findByText(/SCRIPTED demo mode/)).toBeTruthy()

    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'cancel 5' } })
    fireEvent.click(screen.getByRole('button', { name: 'Send' }))
    await vi.waitFor(() => expect(stream).toBeDefined())
    stream.enqueue(
      event({
        type: 'confirm_required',
        ...{ approvalId: 'a1', tool: 'cancel_order', arguments: {}, expiresAt: '2999-01-01T00:00:00Z' },
      }),
    )
    fireEvent.click(await screen.findByRole('button', { name: 'Yes' }))
    await vi.waitFor(() => expect(screen.queryByRole('button', { name: 'Yes' })).toBeNull())
    expect(fetchMock.mock.calls.map(([url]) => url)).toContain('/api/approvals/a1')

    // The stream ends without `done`: the user is told, and can write again.
    stream.close()
    expect((await screen.findByRole('alert')).textContent).toContain('connection closed')
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'again' } })
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Send' }).disabled).toBe(false)
    expect(document.body.textContent).not.toContain('secret-token')
  })

  it('reports an expired session', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(null, { status: 401 })))
    const onUnauthorized = vi.fn()

    render(<Chat token="t" onUnauthorized={onUnauthorized} />)

    await vi.waitFor(() => expect(onUnauthorized).toHaveBeenCalled())
  })
})
