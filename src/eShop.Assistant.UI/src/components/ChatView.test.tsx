// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { Chat } from './Chat'

const encode = (data: { type: string }) =>
  new TextEncoder().encode(`event: ${data.type}\ndata: ${JSON.stringify(data)}\n\n`)

// The host: `/api/info`, the approvals, and a chat stream that the test feeds. Abort behaves like fetch.
const host = (role = 'support') => {
  const sent: string[] = []
  let stream!: ReadableStreamDefaultController<Uint8Array>
  let signal: AbortSignal | undefined
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init: RequestInit) => {
      if (url.endsWith('/api/info')) return Response.json({ mode: 'scripted', model: 'm', role, tools: [] })
      if (url.includes('/api/approvals/')) return new Response(null, { status: 204 })
      sent.push((JSON.parse(init.body as string) as { message: string }).message)
      signal = init.signal ?? undefined
      return new Response(
        new ReadableStream<Uint8Array>({
          start: (c) => {
            stream = c
            signal?.addEventListener('abort', () => c.error(new DOMException('aborted', 'AbortError')))
          },
        }),
      )
    }),
  )
  const push = async (data: { type: string } & Record<string, unknown>) => {
    await vi.waitFor(() => expect(stream).toBeDefined())
    await act(async () => stream.enqueue(encode(data)))
  }
  return { sent, push, signal: () => signal }
}

const send = (text: string) => {
  fireEvent.change(screen.getByRole('textbox'), { target: { value: text } })
  fireEvent.click(screen.getByRole('button', { name: 'Send' }))
}

const screenWidth = (width: number) =>
  vi.stubGlobal('matchMedia', (query: string) => {
    const [, kind, px] = /(min|max)-width: (\d+)px/.exec(query)!
    return {
      matches: kind === 'min' ? width >= Number(px) : width <= Number(px),
      addEventListener: () => {},
      removeEventListener: () => {},
    }
  })

const call = (id: string, name: string, decision: string, layer: string | null = null) => ({
  type: 'tool_call',
  id,
  name,
  arguments: {},
  decision,
  layer,
})

const renderChat = () => render(<Chat token="t" onUnauthorized={() => {}} />)

describe('Chat view', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    sessionStorage.clear()
  })


  it.each([
    ['support', true],
    ['customer', false],
  ])('suggests questions for the %s role and sends the clicked one', async (role, seesOrders) => {
    const { sent } = host(role)
    renderChat()
    const catalog = await screen.findByRole('button', { name: 'Is the Trail Guide Map in stock?' })
    expect(screen.getByRole('heading', { name: 'How can I help?' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Which orders are stuck?' }) !== null).toBe(seesOrders)

    fireEvent.click(catalog)

    await vi.waitFor(() => expect(sent).toEqual(['Is the Trail Guide Map in stock?']))
    expect(screen.queryByRole('heading', { name: 'How can I help?' })).toBeNull()
  })

  it('stops the stream and stays quiet about it', async () => {
    const { push, signal } = host()
    renderChat()
    send('hello')
    await push({ type: 'text', delta: 'Partial' })

    fireEvent.click(screen.getByRole('button', { name: 'Stop' }))

    await screen.findByRole('button', { name: 'Send' })
    expect(signal()?.aborted).toBe(true)
    expect(screen.queryByRole('alert')).toBeNull()
    expect(screen.queryByRole('status', { name: 'Assistant is typing' })).toBeNull()
    expect(document.body.textContent).toContain('Partial')
  })

  it('shows typing dots until the first text', async () => {
    const { push } = host()
    renderChat()
    send('hello')
    expect(screen.getByRole('status', { name: 'Assistant is typing' })).toBeTruthy()

    await push({ type: 'text', delta: 'Hi' })

    expect(screen.queryByRole('status', { name: 'Assistant is typing' })).toBeNull()
  })

  it('puts a chip for each tool call between the messages, and the chip opens the activity', async () => {
    const { push } = host()
    renderChat()
    send('cancel 5')
    await push({ type: 'text', delta: 'Checking.' })
    await push(call('c1', 'cancel_order', 'denied', 'host'))
    await push({ type: 'text', delta: 'I could not.' })

    const chip = screen.getByRole('button', { name: 'Cancel order · denied' })
    expect(chip.getAttribute('data-status')).toBe('denied')
    expect(chip.querySelector('[data-icon="shield"]')).not.toBeNull()
    const order = screen.getByRole('list', { name: 'Conversation' }).textContent!
    expect(order.indexOf('Checking.')).toBeLessThan(order.indexOf('Cancel order'))
    expect(order.indexOf('Cancel order')).toBeLessThan(order.indexOf('I could not.'))

    expect(screen.queryByRole('complementary', { name: 'Activity' })).toBeNull()
    fireEvent.click(chip)
    expect(screen.getByRole('complementary', { name: 'Activity' }).textContent).toContain('denied by host')
  })

  it('shows waiting, success and failure on the chips', async () => {
    const { push } = host()
    renderChat()
    send('look')
    await push(call('c1', 'find_stuck_orders', 'allowed'))
    const chip = screen.getByRole('button', { name: 'Searched stuck orders · allowed' })
    expect(chip.getAttribute('data-status')).toBe('waiting')

    await push({ type: 'tool_result', id: 'c1', ok: true, text: '[]' })
    expect(chip.getAttribute('data-status')).toBe('ok')

    await push(call('c2', 'some_new_tool', 'allowed'))
    await push({ type: 'tool_result', id: 'c2', ok: false, text: 'boom' })
    expect(screen.getByRole('button', { name: 'some_new_tool · failed' }).getAttribute('data-status')).toBe('failed')
  })

  it.each([
    ['Keep order', 'You kept order #9002'],
    ['Cancel order', 'You approved cancelling order #9002'],
  ])('collapses the card to a summary after %s', async (answer, summary) => {
    const { push } = host()
    renderChat()
    send('cancel 9002')
    await push({
      type: 'confirm_required',
      approvalId: 'a1',
      tool: 'cancel_order',
      arguments: { order_id: 9002, reason: 'stuck' },
      expiresAt: '2999-01-01T00:00:00Z',
    })

    fireEvent.click(screen.getByRole('button', { name: answer }))

    expect(await screen.findByText(summary)).toBeTruthy()
    expect(screen.queryByRole('region', { name: 'Confirmation' })).toBeNull()
  })

  const composer = () => screen.getByRole('textbox', { name: 'Message' })
  const card = {
    type: 'confirm_required',
    approvalId: 'a1',
    tool: 'cancel_order',
    arguments: { order_id: 9002 },
    expiresAt: '2999-01-01T00:00:00Z',
  }

  it.each(['Keep order', 'Cancel order'])('returns the focus to the composer after %s', async (answer) => {
    const { push } = host()
    renderChat()
    send('cancel 9002')
    await push(card)
    const button = screen.getByRole('button', { name: answer })
    button.focus()

    fireEvent.click(button)

    await vi.waitFor(() => expect(document.activeElement).toBe(composer()))
  })

  it('returns the focus to the composer after Send and after Stop', async () => {
    const { push } = host()
    renderChat()
    screen.getByRole('button', { name: 'Show activity' }).focus()
    send('hello')
    expect(document.activeElement).toBe(composer())

    await push({ type: 'text', delta: 'Hi' })
    const stop = screen.getByRole('button', { name: 'Stop' })
    stop.focus()
    fireEvent.click(stop)

    expect(document.activeElement).toBe(composer())
  })

  it('lets the user dismiss a limit message', async () => {
    const { push } = host()
    renderChat()
    send('hello')
    await push({ type: 'limit_reached', limit: 'tool calls' })
    const banner = screen.getByRole('alert')
    expect(banner.textContent).toContain('Limit reached: tool calls')

    fireEvent.click(within(banner).getByRole('button', { name: 'Dismiss' }))

    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('follows new content only near the bottom', async () => {
    const { push } = host()
    renderChat()
    send('hello')
    const scroller = screen.getByTestId('scroller')
    Object.defineProperty(scroller, 'scrollHeight', { value: 1000, configurable: true })
    Object.defineProperty(scroller, 'clientHeight', { value: 400, configurable: true })

    await push({ type: 'text', delta: 'one' })
    expect(scroller.scrollTop).toBe(1000)

    scroller.scrollTop = 100
    fireEvent.scroll(scroller)
    await push({ type: 'text', delta: ' two' })
    expect(scroller.scrollTop).toBe(100)

    fireEvent.click(screen.getByRole('button', { name: /New messages/ }))
    expect(scroller.scrollTop).toBe(1000)
    expect(screen.queryByRole('button', { name: /New messages/ })).toBeNull()
  })

  it('leaves a reader who scrolled up in place when a turn starts with a tool call', async () => {
    const { push } = host()
    renderChat()
    send('hello')
    const scroller = screen.getByTestId('scroller')
    Object.defineProperty(scroller, 'scrollHeight', { value: 1000, configurable: true })
    Object.defineProperty(scroller, 'clientHeight', { value: 400, configurable: true })
    scroller.scrollTop = 100
    fireEvent.scroll(scroller)

    await push(call('c1', 'find_orders', 'allowed'))

    expect(scroller.scrollTop).toBe(100)
  })

  it('shows the brand in the header', () => {
    host()
    renderChat()

    expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('AI-native Marketplace')
  })

  it.each([375, 1024, 1440])('keeps the activity closed by default at %i px', (width) => {
    screenWidth(width)
    host()
    renderChat()

    expect(screen.queryByRole('complementary', { name: 'Activity' })).toBeNull()
    expect(screen.queryByRole('dialog', { name: 'Activity' })).toBeNull()
  })

  it('remembers that the activity was opened or closed', () => {
    host()
    renderChat()
    fireEvent.click(screen.getByRole('button', { name: 'Show activity' }))
    cleanup()

    renderChat()
    fireEvent.click(screen.getByRole('button', { name: 'Close activity' }))
    cleanup()

    renderChat()
    expect(screen.queryByRole('complementary', { name: 'Activity' })).toBeNull()
  })

  it('starts closed when the storage is not available', () => {
    const storage = vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('denied')
    })
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('denied')
    })
    host()
    renderChat()
    expect(screen.queryByRole('complementary', { name: 'Activity' })).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: 'Show activity' }))

    expect(screen.getByRole('complementary', { name: 'Activity' })).toBeTruthy()
    expect(storage).toHaveBeenCalled()
    vi.restoreAllMocks()
  })

  it('traps the focus in the narrow drawer and closes it on Escape', () => {
    screenWidth(600)
    host()
    renderChat()
    const toggle = screen.getByRole('button', { name: 'Show activity' })
    toggle.focus()

    fireEvent.click(toggle)
    const drawer = screen.getByRole('dialog', { name: 'Activity' })
    const close = within(drawer).getByRole('button', { name: 'Close activity' })
    expect(document.activeElement).toBe(close)
    fireEvent.keyDown(close, { key: 'Tab' })
    expect(drawer.contains(document.activeElement)).toBe(true)

    fireEvent.keyDown(close, { key: 'Escape' })
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(toggle)
  })
})
