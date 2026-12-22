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

const button = (name: 'Cancel order' | 'Keep order') => screen.getByRole<HTMLButtonElement>('button', { name })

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
    ['Cancel order', true],
    ['Keep order', false],
  ] as const)('%s answers %s once and disables both buttons', (name, approve) => {
    const onAnswer = vi.fn()
    render(<ConfirmCard approval={approval} onAnswer={onAnswer} />)

    fireEvent.click(button(name))
    fireEvent.click(button('Cancel order'))
    fireEvent.click(button('Keep order'))

    expect(onAnswer.mock.calls).toEqual([[approve]])
    expect(button('Cancel order').disabled).toBe(true)
    expect(button('Keep order').disabled).toBe(true)
  })

  it('titles the card with the order and lists the arguments', () => {
    render(<ConfirmCard approval={approval} onAnswer={() => {}} />)

    expect(screen.getByRole('heading').textContent).toBe('Confirm: Cancel order #5')
    expect(screen.getAllByRole('definition').map((node) => node.textContent)).toEqual(['5', 'duplicate'])
  })

  it('shrinks the countdown bar with the time left', () => {
    render(<ConfirmCard approval={approval} onAnswer={() => {}} />)
    const bar = screen.getByRole('progressbar')
    expect(bar.getAttribute('aria-valuenow')).toBe('100')

    act(() => void vi.advanceTimersByTime(150_000))

    expect(bar.getAttribute('aria-valuenow')).toBe('50')
  })

  it('puts the keyboard focus on the safe answer', () => {
    render(<ConfirmCard approval={approval} onAnswer={() => {}} />)

    expect(document.activeElement).toBe(button('Keep order'))
  })

  const expire = () => act(async () => void (await vi.advanceTimersByTimeAsync(300_000)))

  it('does not claim anything while the answer is still on its way at the expiry', async () => {
    const { container } = render(<ConfirmCard approval={approval} onAnswer={() => new Promise<boolean>(() => {})} />)

    fireEvent.click(button('Cancel order'))
    await expire()

    expect(container.textContent).toContain('Sending your answer…')
    expect(container.textContent).not.toContain('nothing was')
  })

  it('does not say it is still sending once the host refused the answer', async () => {
    const { container } = render(<ConfirmCard approval={approval} onAnswer={async () => true} />)

    fireEvent.click(button('Cancel order'))
    await expire()

    expect(container.textContent).toContain('This confirmation is closed.')
    expect(container.textContent).not.toContain('Sending')
    expect(container.textContent).not.toContain('nothing was')
  })

  it('does not say nothing was cancelled after an approval that may have arrived', async () => {
    const { container } = render(<ConfirmCard approval={approval} onAnswer={async () => false} />)

    await act(async () => void fireEvent.click(button('Cancel order')))
    await expire()

    expect(container.textContent).toContain('your answer may not have arrived')
    expect(container.textContent).not.toContain('nothing was')
  })

  it('takes no labels or order number from prototype keys or aliases', () => {
    const args = { constructor: 'x', toString: 'y', orderId: 7 }
    render(<ConfirmCard approval={{ ...approval, arguments: args }} onAnswer={() => {}} />)

    expect(screen.getByRole('heading').textContent).toBe('Confirm: Cancel order')
    expect(screen.getAllByRole('term').map((node) => node.textContent)).toEqual(['constructor', 'toString', 'orderId'])
  })

  it('counts down and disables both buttons at the expiry', () => {
    const onAnswer = vi.fn()
    const { container } = render(<ConfirmCard approval={approval} onAnswer={onAnswer} />)

    act(() => void vi.advanceTimersByTime(61_000))
    expect(container.textContent).toContain('3:59')
    expect(button('Cancel order').disabled).toBe(false)

    act(() => void vi.advanceTimersByTime(239_000))
    expect(container.textContent).toContain('expired')
    expect(button('Cancel order').disabled).toBe(true)
    expect(button('Keep order').disabled).toBe(true)

    fireEvent.click(button('Cancel order'))
    expect(onAnswer).not.toHaveBeenCalled()
  })
})
