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
