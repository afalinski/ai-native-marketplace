import { useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import type { ChatState, Confirmation, Position } from '../chatReducer'
import { ActivityChip } from './ActivityChip'
import { ConfirmCard } from './ConfirmCard'
import { ArrowDownIcon, CheckIcon, LogoIcon, ShieldIcon, WarningIcon } from './icons'
import { Markdown } from './Markdown'
import { callStatus, confirmationSummary } from './toolCalls'

interface Props {
  state: ChatState
  empty: ReactNode
  onAnswer: (approvalId: string, approve: boolean) => Promise<boolean>
  onOpenActivity: (index: number) => void
}

/** Closer than this to the end counts as reading the newest content. */
const nearBottom = 80

const summaryIcons = { approved: CheckIcon, rejected: ShieldIcon, expired: WarningIcon, closed: WarningIcon }

function Summary({ confirmation }: { confirmation: Confirmation }) {
  const outcome = confirmation.outcome ?? 'closed'
  const Icon = summaryIcons[outcome]

  return (
    <p className={`confirm-summary confirm-summary-${outcome}`}>
      <Icon />
      <span>{confirmationSummary(confirmation)}</span>
    </p>
  )
}

export function Conversation({ state, empty, onAnswer, onOpenActivity }: Props) {
  const { messages, trace, confirmations, pending, busy, afterToolCall } = state
  const scroller = useRef<HTMLDivElement>(null)
  const follow = useRef(true)
  const [unseen, setUnseen] = useState(false)
  const count = messages.length
  const shownCount = useRef(0)

  const toEnd = () => {
    const element = scroller.current!
    element.scrollTop = element.scrollHeight
    follow.current = true
    setUnseen(false)
  }

  useLayoutEffect(() => {
    if (count === 0) return
    // Sending a message always shows it; what follows it only moves a reader who is at the end.
    const sent = count > shownCount.current && messages.at(-1)?.role === 'user'
    shownCount.current = count
    if (follow.current || sent) toEnd()
    else setUnseen(true)
  }, [count, messages, trace, confirmations])

  // A growing composer or a smaller window shortens the view: keep the end of the conversation in it.
  useLayoutEffect(() => {
    if (typeof ResizeObserver === 'undefined') return

    const element = scroller.current!
    const observer = new ResizeObserver(() => {
      if (follow.current && shownCount.current > 0) element.scrollTop = element.scrollHeight
    })
    observer.observe(element)
    return () => observer.disconnect()
  }, [])

  const onScroll = () => {
    const { scrollTop, scrollHeight, clientHeight } = scroller.current!
    follow.current = scrollHeight - scrollTop - clientHeight < nearBottom
    if (follow.current) setUnseen(false)
  }

  // Tool activity in the order it happened, each placed after the messages that came before it.
  const activity: (Position & { node: ReactNode; key: string })[] = [
    ...trace.map((entry, index) => ({
      after: entry.after,
      seq: entry.seq,
      key: `call-${index}`,
      node: (
        <ActivityChip
          entry={entry}
          status={callStatus(entry, busy && index === trace.length - 1)}
          onOpen={() => onOpenActivity(index)}
        />
      ),
    })),
    ...confirmations.map((confirmation) => ({
      after: confirmation.after,
      seq: confirmation.seq,
      key: `confirm-${confirmation.approvalId}`,
      node:
        pending?.approvalId === confirmation.approvalId ? (
          <ConfirmCard approval={pending} onAnswer={(approve) => onAnswer(pending.approvalId, approve)} />
        ) : (
          <Summary confirmation={confirmation} />
        ),
    })),
  ].sort((a, b) => a.seq - b.seq)

  const items: ReactNode[] = []
  for (let index = 0; index <= count; index++) {
    for (const item of activity) {
      if (item.after === index) {
        items.push(
          <li key={item.key} className="item-activity">
            {item.node}
          </li>,
        )
      }
    }

    const message = messages[index]
    if (!message) continue

    items.push(
      message.role === 'user' ? (
        <li key={`message-${index}`} className="item-user">
          <span className="visually-hidden">You: </span>
          <div className="bubble">{message.text}</div>
        </li>
      ) : (
        <li key={`message-${index}`} className="item-assistant">
          <span className="avatar">
            <LogoIcon />
          </span>
          <span className="visually-hidden">Assistant: </span>
          <Markdown text={message.text} />
        </li>
      ),
    )
  }

  const typing = busy && !pending && (messages.at(-1)?.role === 'user' || afterToolCall)

  return (
    <div className="conversation">
      <div ref={scroller} className="scroller" data-testid="scroller" onScroll={onScroll}>
        <div className="column">
          {count === 0 && empty}
          <ol className="timeline" aria-label="Conversation" aria-live="polite">
            {items}
          </ol>
          {typing && (
            <div className="typing" role="status" aria-label="Assistant is typing">
              <span />
              <span />
              <span />
            </div>
          )}
        </div>
      </div>
      {unseen && (
        <button type="button" className="new-messages" onClick={toEnd}>
          <ArrowDownIcon />
          New messages
        </button>
      )}
    </div>
  )
}
