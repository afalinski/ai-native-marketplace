import { useLayoutEffect, useRef, useState, type FormEvent, type KeyboardEvent, type RefObject } from 'react'
import { SendIcon, StopIcon } from './icons'

interface Props {
  busy: boolean
  onSend: (text: string) => void
  onStop: () => void
  /** Lets the chat put the keyboard back into the field. */
  inputRef?: RefObject<HTMLTextAreaElement | null>
  /** The host refuses a longer message. Its value arrives with `/api/info`; until then this is its default. */
  maxLength?: number
}

export function Composer({ busy, onSend, onStop, inputRef, maxLength = 4000 }: Props) {
  const [draft, setDraft] = useState('')
  const ownRef = useRef<HTMLTextAreaElement>(null)
  const box = inputRef ?? ownRef
  const text = draft.trim()

  // Grows with the text; the stylesheet caps it at six lines.
  useLayoutEffect(() => {
    const element = box.current!
    element.style.height = 'auto'
    if (element.scrollHeight) element.style.height = `${element.scrollHeight}px`
  }, [box, draft])

  const submit = (e?: FormEvent) => {
    e?.preventDefault()
    if (!text || busy) return

    setDraft('')
    onSend(text)
  }

  const onKeyDown = (e: KeyboardEvent) => {
    // Enter also confirms a word in an input method editor.
    if (e.key !== 'Enter' || e.shiftKey || e.nativeEvent.isComposing) return

    e.preventDefault()
    submit()
  }

  return (
    <form className="composer" onSubmit={submit}>
      <div className="composer-box">
        <textarea
          ref={box}
          rows={1}
          aria-label="Message"
          placeholder="Ask about orders, buyers or the catalog…"
          value={draft}
          maxLength={maxLength}
          onChange={(e) => setDraft(e.target.value)}
          onKeyDown={onKeyDown}
        />
        {busy ? (
          // The keys keep React from turning the clicked Stop button into a submit button.
          <button key="stop" type="button" className="send" aria-label="Stop" title="Stop" onClick={onStop}>
            <StopIcon />
          </button>
        ) : (
          <button key="send" type="submit" className="send" aria-label="Send" title="Send" disabled={!text}>
            <SendIcon />
          </button>
        )}
      </div>
      <p className="composer-hint">
        Assistant can make mistakes. Changes always ask for your confirmation.
        {draft.length >= maxLength * 0.9 && (
          <span className="composer-count">
            {draft.length} / {maxLength} characters
          </span>
        )}
      </p>
    </form>
  )
}
