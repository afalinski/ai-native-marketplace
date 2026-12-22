import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import type { TraceEntry } from '../chatReducer'
import { CloseIcon } from './icons'
import { splitResults, toolLabel } from './toolCalls'
import './trace.css'

interface Props {
  trace: TraceEntry[]
  busy: boolean
  /** The index of the entry to bring into view. */
  selected?: number | null
  /** An overlay that keeps the focus inside and closes on Escape. */
  drawer?: boolean
  onClose?: () => void
}

function pretty(text: string): string {
  try {
    const value: unknown = JSON.parse(text)
    return typeof value === 'object' && value !== null ? JSON.stringify(value, null, 2) : text
  } catch {
    return text
  }
}

function Result({ label, text }: { label: string; text: string }) {
  const [open, setOpen] = useState(false)
  const shown = pretty(text)
  const long = shown.split('\n').length > 6 || shown.length > 400

  return (
    <div className={label === 'failed' ? 'result result-failed' : 'result'}>
      <span className="result-label">{label}: </span>
      <pre className={long && !open ? 'clamped' : undefined}>{shown}</pre>
      {long && (
        <button type="button" className="link-button" aria-expanded={open} onClick={() => setOpen(!open)}>
          {open ? 'Show less' : 'Show all'}
        </button>
      )}
    </div>
  )
}

const focusable = 'button:not(:disabled), a[href], summary'

export function TracePanel({ trace, busy, selected = null, drawer = false, onClose }: Props) {
  const panel = useRef<HTMLElement>(null)
  const list = useRef<HTMLOListElement>(null)

  useEffect(() => {
    if (selected !== null) list.current?.children[selected]?.scrollIntoView?.({ block: 'nearest' })
  }, [selected])

  useEffect(() => {
    if (!drawer) return

    const opener = document.activeElement as HTMLElement | null
    panel.current?.querySelector<HTMLElement>(focusable)?.focus()
    return () => opener?.focus()
  }, [drawer])

  const onKeyDown = (e: KeyboardEvent) => {
    if (!drawer) return
    if (e.key === 'Escape') onClose?.()
    if (e.key !== 'Tab') return

    const items = [...panel.current!.querySelectorAll<HTMLElement>(focusable)]
    const edge = e.shiftKey ? items[0] : items.at(-1)
    if (document.activeElement === edge || document.activeElement === panel.current) {
      e.preventDefault()
      ;(e.shiftKey ? items.at(-1) : items[0])?.focus()
    }
  }

  return (
    <aside
      ref={panel}
      className={drawer ? 'trace trace-drawer' : 'trace'}
      aria-label="Activity"
      role={drawer ? 'dialog' : undefined}
      aria-modal={drawer || undefined}
      tabIndex={-1}
      onKeyDown={onKeyDown}
    >
      <div className="trace-head">
        <h2>Activity</h2>
        <span className="count">{trace.length}</span>
        {onClose && (
          <button type="button" className="icon-button" aria-label="Close activity" onClick={onClose}>
            <CloseIcon />
          </button>
        )}
      </div>
      {trace.length === 0 && <p className="trace-empty">No tool calls yet.</p>}
      <ol ref={list}>
        {trace.map((entry, index) => {
          const { question, outcome } = splitResults(entry)
          return (
            // The list only grows, and a model may reuse a call id.
            <li key={index} className={index === selected ? 'entry entry-selected' : 'entry'}>
              <div className="entry-head">
                <strong>{toolLabel(entry.name)}</strong>
                <span className={`decision decision-${entry.decision}`}>
                  {entry.decision}
                  {entry.layer && ` by ${entry.layer}`}
                </span>
              </div>
              <code className="entry-call">
                {entry.name} {JSON.stringify(entry.arguments)}
              </code>
              {question && (
                <blockquote>
                  <span className="quote-label">Server's question: </span>
                  {question.text}
                </blockquote>
              )}
              {outcome ? (
                <Result label={outcome.ok ? 'result' : 'failed'} text={outcome.text} />
              ) : (
                <p className="no-result">
                  {entry.decision === 'denied'
                    ? 'Not run.'
                    : busy && index === trace.length - 1
                      ? 'Waiting for the result…'
                      : 'No result received: the outcome is unknown.'}
                </p>
              )}
            </li>
          )
        })}
      </ol>
    </aside>
  )
}
