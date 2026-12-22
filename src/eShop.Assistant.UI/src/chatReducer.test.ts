import { describe, expect, it } from 'vitest'
import { chatReducer, initialChatState, type ChatAction, type ChatState } from './chatReducer'

const run = (...actions: ChatAction[]): ChatState => actions.reduce(chatReducer, initialChatState)

const confirm: ChatAction = {
  type: 'confirm_required',
  approvalId: 'a1',
  tool: 'cancel_order',
  arguments: { orderId: 5 },
  expiresAt: '2026-12-22T12:00:00+00:00',
}

const approvedCall: ChatAction = {
  type: 'tool_call',
  id: 'c1',
  name: 'cancel_order',
  arguments: { orderId: 5 },
  decision: 'approved',
  layer: null,
}

describe('chatReducer', () => {
  it('user_message adds the message, sets busy and clears the banner', () => {
    const state = run({ type: 'error', message: 'boom' }, { type: 'user_message', text: 'hello' })

    expect(state.messages).toEqual([{ role: 'user', text: 'hello' }])
    expect(state.busy).toBe(true)
    expect(state.banner).toBeNull()
  })

  it('text deltas append', () => {
    const state = run(
      { type: 'user_message', text: 'hello' },
      { type: 'text', delta: 'Hi ' },
      { type: 'text', delta: 'there' },
    )

    expect(state.messages).toEqual([
      { role: 'user', text: 'hello' },
      { role: 'assistant', text: 'Hi there' },
    ])
  })

  it('confirm_required sets pending', () => {
    expect(run(confirm).pending).toEqual({
      approvalId: 'a1',
      tool: 'cancel_order',
      arguments: { orderId: 5 },
      expiresAt: '2026-12-22T12:00:00+00:00',
    })
  })

  it('confirm_required keeps the preview for the card', () => {
    const preview = { tool: 'get_order', ok: true, data: { buyerName: 'Jane' }, note: null }

    expect(run({ ...confirm, preview } as ChatAction).pending?.preview).toEqual(preview)
  })

  it('approval_sent clears pending', () => {
    expect(run(confirm, { type: 'approval_sent', approvalId: 'a1' }).pending).toBeNull()
  })

  it('approval_sent for an older card keeps the current one', () => {
    expect(run(confirm, { type: 'approval_sent', approvalId: 'old' }).pending?.approvalId).toBe('a1')
  })

  it('a tool_call for the pending tool closes the card', () => {
    // The approval expired on the host: no approval_sent ever happens.
    const state = run(confirm, { ...approvedCall, decision: 'denied', layer: 'approval' })

    expect(state.pending).toBeNull()
    expect(state.trace[0]).toMatchObject({ decision: 'denied', layer: 'approval', ok: null, result: null })
  })

  it('last tool_result for an id is final', () => {
    const state = run(
      approvedCall,
      { type: 'tool_result', id: 'c1', ok: true, text: 'Cancel order 5?' },
      { type: 'tool_result', id: 'c1', ok: false, text: 'refused' },
    )

    expect(state.trace).toHaveLength(1)
    expect(state.trace[0]).toMatchObject({ ok: false, result: 'refused' })
    expect(state.trace[0].results).toEqual([
      { ok: true, text: 'Cancel order 5?' },
      { ok: false, text: 'refused' },
    ])
  })

  it('a reused call id gets its result on the newest entry', () => {
    const state = run(
      approvedCall,
      { type: 'tool_result', id: 'c1', ok: true, text: 'first' },
      approvedCall,
      { type: 'tool_result', id: 'c1', ok: true, text: 'second' },
    )

    expect(state.trace.map((entry) => entry.result)).toEqual(['first', 'second'])
  })

  it('limit_reached sets banner', () => {
    expect(run({ type: 'limit_reached', limit: 'tokens' }).banner).toEqual({ kind: 'limit', text: 'tokens' })
  })

  it('error sets banner', () => {
    expect(run({ type: 'error', message: 'boom' }).banner).toEqual({ kind: 'error', text: 'boom' })
  })

  it('done clears busy and pending and keeps the banner', () => {
    const state = run(
      { type: 'user_message', text: 'hello' },
      confirm,
      { type: 'limit_reached', limit: 'tokens' },
      { type: 'done' },
    )

    expect(state.busy).toBe(false)
    expect(state.pending).toBeNull()
    expect(state.banner).not.toBeNull()
  })

  it('ignores an unknown event type', () => {
    const state = chatReducer(initialChatState, { type: 'heartbeat' } as unknown as ChatAction)

    expect(state).toBe(initialChatState)
  })
})

describe('chatReducer text after a tool call', () => {
  it('starts a new assistant message', () => {
    const state = run(
      { type: 'user_message', text: 'cancel 5' },
      { type: 'text', delta: 'Let me ' },
      { type: 'text', delta: 'check.' },
      approvedCall,
      { type: 'tool_result', id: 'c1', ok: true, text: 'done' },
      { type: 'text', delta: 'Order 5 ' },
      { type: 'text', delta: 'is cancelled.' },
    )

    expect(state.messages.map((m) => m.text)).toEqual(['cancel 5', 'Let me check.', 'Order 5 is cancelled.'])
  })
})

describe('chatReducer positions and confirmations', () => {
  const outcome = (...actions: ChatAction[]) => run(...actions).confirmations.map((c) => c.outcome)
  const denied: ChatAction = { ...approvedCall, decision: 'denied', layer: 'approval' }

  it('keeps where a tool call happened among the messages', () => {
    const state = run(
      { type: 'user_message', text: 'cancel 5' },
      { type: 'text', delta: 'Checking.' },
      confirm,
      approvedCall,
      { type: 'text', delta: 'Done.' },
    )

    expect(state.confirmations[0]).toMatchObject({ after: 2, seq: 0 })
    expect(state.trace[0]).toMatchObject({ after: 2, seq: 1 })
  })

  it.each([
    [true, 'approved'],
    [false, 'rejected'],
  ] as const)('keeps the answer %s of a confirmation', (approve, expected) => {
    expect(outcome(confirm, { type: 'approval_sent', approvalId: 'a1', approve })).toEqual([expected])
  })

  it('keeps the answer when the tool call overtakes it', () => {
    expect(outcome(confirm, denied, { type: 'approval_sent', approvalId: 'a1', approve: false })).toEqual(['rejected'])
  })

  it.each([
    ['2000-01-01T00:00:00Z', 'expired'],
    ['2999-01-01T00:00:00Z', 'closed'],
  ])('labels a denial without an answer, for a card expiring %s, as %s', (expiresAt, expected) => {
    expect(outcome({ ...confirm, expiresAt }, denied)).toEqual([expected])
  })

  it('marks an unanswered confirmation as closed when the turn ends', () => {
    expect(outcome(confirm, { type: 'done' })).toEqual(['closed'])
  })

  it('dismiss_banner clears the banner', () => {
    expect(run({ type: 'error', message: 'boom' }, { type: 'dismiss_banner' }).banner).toBeNull()
  })
})
