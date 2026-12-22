import { useEffect, useRef, useState } from 'react'
import type { PendingApproval } from '../chatReducer'
import { WarningIcon } from './icons'
import { OrderPreview } from './OrderPreview'
import { orderRef, toolLabel } from './toolCalls'
import './confirm.css'

interface Props {
  approval: PendingApproval
  /** Resolving to false means the answer did not arrive: the buttons open again. */
  onAnswer: (approve: boolean) => void | Promise<boolean>
}

const argumentLabels: Record<string, string> = { order_id: 'Order', reason: 'Reason' }

/** Render it with `key={approvalId}`: the card remembers that it was answered. */
export function ConfirmCard({ approval, onAnswer }: Props) {
  const [now, setNow] = useState(() => Date.now())
  const [answered, setAnswered] = useState(false)
  // True once the host has replied to the answer (a card that stays after that is dead).
  const [settled, setSettled] = useState(false)
  // An approval that failed on the way may still have reached the host.
  const [triedApprove, setTriedApprove] = useState(false)
  const safeButton = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])

  // The keyboard starts on the answer that changes nothing.
  useEffect(() => safeButton.current?.focus(), [])

  const secondsLeft = Math.max(0, Math.ceil((Date.parse(approval.expiresAt) - now) / 1000))
  const [total] = useState(secondsLeft)
  const percentLeft = total ? Math.round((secondsLeft / total) * 100) : 0
  const expired = secondsLeft === 0
  const disabled = answered || expired
  const cancel = approval.tool === 'cancel_order'
  const time = `${Math.floor(secondsLeft / 60)}:${String(secondsLeft % 60).padStart(2, '0')}`

  const answer = async (approve: boolean) => {
    setAnswered(true)
    if (approve) setTriedApprove(true)
    if ((await onAnswer(approve)) === false) setAnswered(false)
    else setSettled(true)
  }

  // "Nothing was cancelled" only when no answer of ours can have said otherwise.
  const expiryText = answered
    ? settled
      ? 'This confirmation is closed.'
      : 'Sending your answer…'
    : triedApprove
      ? 'Confirmation expired — your answer may not have arrived'
      : `Confirmation expired — nothing was ${cancel ? 'cancelled' : 'changed'}`

  return (
    <section className="confirm" aria-label="Confirmation">
      <h2>
        <WarningIcon />
        {`Confirm: ${toolLabel(approval.tool)}${orderRef(approval.arguments)}`}
      </h2>
      <dl>
        {Object.entries(approval.arguments).map(([name, value]) => (
          <div key={name}>
            <dt>{Object.hasOwn(argumentLabels, name) ? argumentLabels[name] : name.replaceAll('_', ' ')}</dt>
            <dd>{typeof value === 'string' ? value : JSON.stringify(value)}</dd>
          </div>
        ))}
      </dl>
      <details>
        <summary>
          Raw request: <code>{approval.tool}</code>
        </summary>
        <pre>{JSON.stringify(approval.arguments, null, 2)}</pre>
      </details>
      {approval.preview && <OrderPreview preview={approval.preview} />}
      <div
        className="countdown"
        role="progressbar"
        aria-label="Time left to answer"
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={percentLeft}
        aria-valuetext={`${time} left`}
      >
        <div style={{ width: `${percentLeft}%` }} />
      </div>
      {/* Inside a live region; a countdown must not be read out every second. */}
      <p className="countdown-text" aria-live={expired ? 'polite' : 'off'}>
        {expired ? expiryText : `${time} left`}
      </p>
      <div className="confirm-actions">
        <button
          ref={safeButton}
          type="button"
          className="button button-neutral"
          disabled={disabled}
          onClick={() => void answer(false)}
        >
          {cancel ? 'Keep order' : 'Reject'}
        </button>
        <button type="button" className="button button-danger" disabled={disabled} onClick={() => void answer(true)}>
          {cancel ? 'Cancel order' : 'Approve'}
        </button>
      </div>
    </section>
  )
}
