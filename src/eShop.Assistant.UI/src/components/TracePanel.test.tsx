// @vitest-environment jsdom
import { cleanup, render } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import type { TraceEntry, ToolResult } from '../chatReducer'
import { TracePanel } from './TracePanel'

const question: ToolResult = { ok: true, text: 'Cancel order #5?' }

const entry = (results: ToolResult[], patch: Partial<TraceEntry> = {}): TraceEntry => ({
  id: 'c1',
  name: 'cancel_order',
  arguments: { order_id: 5 },
  decision: 'approved',
  layer: null,
  ok: results.at(-1)?.ok ?? null,
  result: results.at(-1)?.text ?? null,
  results,
  after: 0,
  seq: 0,
  ...patch,
})

const text = (e: TraceEntry, busy = false) => render(<TracePanel trace={[e]} busy={busy} />).container.textContent

describe('TracePanel', () => {
  afterEach(cleanup)

  it("labels the server's question and shows the outcome", () => {
    const shown = text(entry([question, { ok: false, text: 'refused' }]))

    expect(shown).toContain("Server's question: Cancel order #5?")
    expect(shown).toContain('failed: refused')
  })

  it('does not show a question alone as the outcome', () => {
    const shown = text(entry([question]))

    expect(shown).toContain("Server's question: Cancel order #5?")
    expect(shown).not.toContain('result: ')
    expect(shown).toContain('No result received')
  })

  it('does not call a successful result a success', () => {
    const shown = text(entry([question, { ok: true, text: 'Not cancelled: the user did not confirm.' }]))

    expect(shown).toContain('result: Not cancelled: the user did not confirm.')
    expect(shown).not.toContain('ok: ')
  })

  it('shows a failure without a question as the outcome', () => {
    const shown = text(entry([{ ok: false, text: 'Not cancelled: Paid' }]))

    expect(shown).not.toContain("Server's question")
    expect(shown).toContain('failed: Not cancelled: Paid')
  })

  it('shows the decision and the layer of a denied call', () => {
    const shown = text(entry([], { decision: 'denied', layer: 'host' }))

    expect(shown).toContain('denied by host')
    expect(shown).toContain('Not run')
  })
})

describe('TracePanel results', () => {
  afterEach(cleanup)

  const envelope = (text: string) => ({ $type: 'text', text })

  const shown = (value: unknown) => {
    const result = { ok: true, text: JSON.stringify(value) }
    const { container } = render(<TracePanel trace={[entry([result], { decision: 'allowed' })]} busy={false} />)
    const raw = container.querySelector('details.raw')
    return {
      text: container.querySelector('.result > pre')!.textContent,
      plain: container.querySelector('.result > pre')!.classList.contains('plain'),
      raw: raw?.querySelector('pre')?.textContent,
      open: raw?.hasAttribute('open'),
    }
  }

  it('pretty-prints the JSON inside an MCP text envelope, and keeps the raw value collapsed', () => {
    const value = envelope('{"orders":[{"id":9002}]}')

    expect(shown(value)).toEqual({
      text: JSON.stringify({ orders: [{ id: 9002 }] }, null, 2),
      plain: false,
      raw: JSON.stringify(value),
      open: false,
    })
  })

  it('shows the plain text inside an envelope as text', () => {
    expect(shown(envelope('Order 9002 cancelled.'))).toMatchObject({ text: 'Order 9002 cancelled.', plain: true })
  })

  it('joins the texts of several content blocks', () => {
    expect(shown([envelope('one'), envelope('two')])).toMatchObject({ text: 'one\ntwo', plain: true })
  })

  it.each([
    { orders: [] },
    [{ id: 1 }],
    [],
    { $type: 'image', text: 'x' },
    [{ $type: 'text', text: 'a' }, { id: 1 }],
  ])('leaves other JSON as it was: %j', (value) => {
    expect(shown(value)).toEqual({ text: JSON.stringify(value, null, 2), plain: false, raw: undefined, open: undefined })
  })

  it('never renders the inner text as HTML', () => {
    const value = envelope('<img src="https://evil.test/x.png">')
    const { container } = render(
      <TracePanel trace={[entry([{ ok: false, text: JSON.stringify(value) }])]} busy={false} />,
    )

    expect(container.querySelector('img')).toBeNull()
    expect(container.textContent).toContain('failed: <img')
  })
})
