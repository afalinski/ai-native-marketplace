// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { PendingApproval } from '../chatReducer'
import { ConfirmCard } from './ConfirmCard'

const approval: PendingApproval = {
  approvalId: 'a1',
  tool: 'cancel_order',
  arguments: { order_id: 5, reason: 'duplicate' },
  expiresAt: '2026-12-22T12:05:00+00:00',
}

const button = (name: 'Yes' | 'No') => screen.getByRole<HTMLButtonElement>('button', { name })

describe('ConfirmCard', () => {
  beforeEach(() => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-12-22T12:00:00+00:00'))
  })

  afterEach(() => {
    cleanup()
    vi.useRealTimers()
  })

  it('shows the tool, the arguments and the time left', () => {
    const { container } = render(<ConfirmCard approval={approval} onAnswer={() => {}} />)

    expect(container.textContent).toContain('cancel_order')
    expect(container.querySelector('pre')?.textContent).toBe(JSON.stringify(approval.arguments, null, 2))
    expect(container.textContent).toContain('5:00')
  })

  it.each([
    ['Yes', true],
    ['No', false],
  ] as const)('%s answers %s once and disables both buttons', (name, approve) => {
    const onAnswer = vi.fn()
    render(<ConfirmCard approval={approval} onAnswer={onAnswer} />)

    fireEvent.click(button(name))
    fireEvent.click(button('Yes'))
    fireEvent.click(button('No'))

    expect(onAnswer.mock.calls).toEqual([[approve]])
    expect(button('Yes').disabled).toBe(true)
    expect(button('No').disabled).toBe(true)
  })

  it('counts down and disables both buttons at the expiry', () => {
    const onAnswer = vi.fn()
    const { container } = render(<ConfirmCard approval={approval} onAnswer={onAnswer} />)

    act(() => void vi.advanceTimersByTime(61_000))
    expect(container.textContent).toContain('3:59')
    expect(button('Yes').disabled).toBe(false)

    act(() => void vi.advanceTimersByTime(239_000))
    expect(container.textContent).toContain('expired')
    expect(button('Yes').disabled).toBe(true)
    expect(button('No').disabled).toBe(true)

    fireEvent.click(button('Yes'))
    expect(onAnswer).not.toHaveBeenCalled()
  })
})
