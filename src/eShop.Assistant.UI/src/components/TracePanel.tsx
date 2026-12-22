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

function parse(text: string): unknown {
  try {
    return JSON.parse(text)
  } catch {
    return undefined
  }
}

function callShape(value: unknown): value is { content: unknown } {
  return typeof value === 'object' && value !== null && 'content' in value
}

/** The content blocks of a serialized MCP `CallToolResult`, `{"content":[…],"isError":true}`. */
function callToolContent(value: unknown): unknown[] | undefined {
  if (!callShape(value)) return undefined

  const { content } = value
  const shaped = Object.keys(value).length === 1 || ('isError' in value && typeof value.isError === 'boolean')
  return shaped && Array.isArray(content) ? content : undefined
}

/** The `structuredContent` of a successful `CallToolResult`: the value that its text blocks repeat. */
function structuredContent(value: unknown): object | undefined {
  if (!callShape(value) || !('structuredContent' in value) || ('isError' in value && value.isError === true)) {
    return undefined
  }

  const structured = value.structuredContent
  return typeof structured === 'object' && structured !== null ? structured : undefined
}

/** The text of the envelope's blocks, or undefined when the value is not a text-only envelope. */
function envelopeText(value: unknown): string | undefined {
  const content = callToolContent(value)
  // Inside `content` the blocks are tagged `type`; on their own, `$type`.
  const blocks: unknown[] = content ?? (Array.isArray(value) ? value : [value])
  const tag = content ? 'type' : '$type'
  const texts = blocks.map((block) => {
    if (typeof block !== 'object' || block === null) return undefined
    const { [tag]: kind, text } = block as Record<string, unknown>
    return kind === 'text' && typeof text === 'string' ? text : undefined
  })
  return texts.length > 0 && texts.every((t) => t !== undefined) ? texts.join('\n') : undefined
}

const truncated = '…[truncated]'

/** What is left of a text envelope that the host cut: the start of its first text. */
function cutText(text: string): string {
  const body = /^(?:\{"content":\[)?\{"\$?type":"text","text":"((?:[^"\\]|\\.)*)/.exec(text.slice(0, -truncated.length))?.[1]
  if (body === undefined) return text

  // The cut can fall inside a \uXXXX escape.
  const inner = parse(`"${body.replace(/\\u[0-9a-fA-F]{0,3}$/, '')}"`)
  return typeof inner === 'string' ? inner + truncated : text
}

/**
 * MCP results arrive serialized: a `{"$type":"text","text":"…"}` block, an array of them, or a `CallToolResult`.
 * Returns what to show; `plain` is prose rather than code, `raw` what it was taken out of.
 */
function readable(text: string): { shown: string; plain: boolean; raw?: string } {
  // A truncated result is no longer valid JSON.
  if (text.endsWith(truncated)) {
    const shown = cutText(text)
    return { shown, plain: true, raw: shown === text ? undefined : text }
  }

  let value = parse(text)
  const structured = structuredContent(value)
  if (structured !== undefined) {
    return { shown: JSON.stringify(structured, null, 2), plain: false, raw: text }
  }

  const inner = envelopeText(value)
  if (inner !== undefined) value = parse(inner)

  const json = typeof value === 'object' && value !== null
  return {
    shown: json ? JSON.stringify(value, null, 2) : (inner ?? text),
    plain: inner !== undefined && !json,
    raw: inner === undefined ? undefined : text,
  }
}

function Result({ label, text }: { label: string; text: string }) {
  const [open, setOpen] = useState(false)
  const { shown, plain, raw } = readable(text)
  const long = shown.split('\n').length > 6 || shown.length > 400

  return (
    <div className={label === 'failed' ? 'result result-failed' : 'result'}>
      <span className="result-label">{label}: </span>
      <pre className={[plain && 'plain', long && !open && 'clamped'].filter(Boolean).join(' ') || undefined}>{shown}</pre>
      {long && (
        <button type="button" className="link-button" aria-expanded={open} onClick={() => setOpen(!open)}>
          {open ? 'Show less' : 'Show all'}
        </button>
      )}
      {raw && (
        <details className="raw">
          <summary>Raw</summary>
          <pre>{raw}</pre>
        </details>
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
