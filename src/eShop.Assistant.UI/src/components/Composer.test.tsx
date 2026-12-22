// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { Composer } from './Composer'

const setup = (busy = false, maxLength?: number) => {
  const onSend = vi.fn()
  const onStop = vi.fn()
  render(<Composer busy={busy} onSend={onSend} onStop={onStop} maxLength={maxLength} />)
  const box = screen.getByRole<HTMLTextAreaElement>('textbox', { name: 'Message' })
  const type = (value: string) => fireEvent.change(box, { target: { value } })
  return { onSend, onStop, box, type }
}

describe('Composer', () => {
  afterEach(cleanup)

  it('sends the trimmed text on Enter and empties the field', () => {
    const { onSend, box, type } = setup()
    type('  hello  ')

    fireEvent.keyDown(box, { key: 'Enter' })

    expect(onSend.mock.calls).toEqual([['hello']])
    expect(box.value).toBe('')
  })

  it('leaves Shift+Enter to the textarea', () => {
    const { onSend, box, type } = setup()
    type('hello')

    // True: the default action (a newline) was not prevented.
    expect(fireEvent.keyDown(box, { key: 'Enter', shiftKey: true })).toBe(true)
    expect(onSend).not.toHaveBeenCalled()
  })

  it('cannot send an empty message', () => {
    const { onSend, box, type } = setup()
    type('   ')

    fireEvent.keyDown(box, { key: 'Enter' })

    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Send' }).disabled).toBe(true)
    expect(onSend).not.toHaveBeenCalled()
  })

  it('limits the message to 4000 characters unless the host says otherwise', () => {
    const { box } = setup()

    expect(box.maxLength).toBe(4000)
  })

  it('counts the characters only near the limit', () => {
    const { box, type } = setup(false, 100)
    expect(box.maxLength).toBe(100)

    type('a'.repeat(89))
    expect(screen.queryByText(/\/ 100 characters/)).toBeNull()

    type('a'.repeat(90))
    expect(screen.getByText('90 / 100 characters')).toBeTruthy()
  })

  it('offers Stop instead of Send while busy, and keeps the draft', () => {
    const { onSend, onStop, box, type } = setup(true)
    type('next')

    fireEvent.keyDown(box, { key: 'Enter' })
    expect(screen.queryByRole('button', { name: 'Send' })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Stop' }))

    expect(onStop).toHaveBeenCalledOnce()
    expect(onSend).not.toHaveBeenCalled()
    expect(box.value).toBe('next')
  })
})
