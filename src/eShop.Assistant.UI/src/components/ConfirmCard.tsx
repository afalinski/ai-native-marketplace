import { useEffect, useState } from 'react'
import type { PendingApproval } from '../chatReducer'

interface Props {
  approval: PendingApproval
  onAnswer: (approve: boolean) => void
}

/** Render it with `key={approvalId}`: the card remembers that it was answered. */
export function ConfirmCard({ approval, onAnswer }: Props) {
  const [now, setNow] = useState(() => Date.now())
  const [answered, setAnswered] = useState(false)

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])

  const secondsLeft = Math.max(0, Math.ceil((Date.parse(approval.expiresAt) - now) / 1000))
  const expired = secondsLeft === 0
  const disabled = answered || expired

  const answer = (approve: boolean) => {
    setAnswered(true)
    onAnswer(approve)
  }

  return (
    <section className="confirm" aria-label="Confirmation">
      <h2>Confirm {approval.tool}</h2>
      <pre>{JSON.stringify(approval.arguments, null, 2)}</pre>
      <p>
        {expired
          ? 'This confirmation has expired.'
          : `Time left: ${Math.floor(secondsLeft / 60)}:${String(secondsLeft % 60).padStart(2, '0')}`}
      </p>
      <button type="button" disabled={disabled} onClick={() => answer(true)}>
        Yes
      </button>
      <button type="button" disabled={disabled} onClick={() => answer(false)}>
        No
      </button>
    </section>
  )
}
