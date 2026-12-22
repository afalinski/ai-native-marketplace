import { useEffect, useReducer, useRef, useState, type FormEvent } from 'react'
import { ApiError, errorText, getInfo, sendApproval, streamChat, type Info } from '../api'
import { chatReducer, initialChatState, type ChatEvent } from '../chatReducer'
import { Banner } from './Banner'
import { ConfirmCard } from './ConfirmCard'
import { ModeBadge } from './ModeBadge'
import { TracePanel } from './TracePanel'

// One conversation per page session.
const conversationId = crypto.randomUUID()

interface Props {
  token: string
  onUnauthorized: () => void
}

export function Chat({ token, onUnauthorized }: Props) {
  const [state, dispatch] = useReducer(chatReducer, initialChatState)
  const [info, setInfo] = useState<Info | null>(null)
  const [infoError, setInfoError] = useState<string | null>(null)
  const [draft, setDraft] = useState('')
  const stream = useRef<AbortController | null>(null)

  // The host stops waiting when the chat goes away.
  useEffect(() => () => stream.current?.abort(), [])

  const fail = (error: unknown, message = errorText(error)) => {
    if (error instanceof ApiError && error.status === 401) onUnauthorized()
    else dispatch({ type: 'error', message })
  }

  useEffect(() => {
    getInfo(token).then(setInfo, (error: unknown) => {
      if (error instanceof ApiError && error.status === 401) onUnauthorized()
      else setInfoError(errorText(error))
    })
  }, [token, onUnauthorized])

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    const message = draft.trim()
    if (!message || state.busy) return

    setDraft('')
    dispatch({ type: 'user_message', text: message })

    stream.current?.abort()
    const controller = new AbortController()
    stream.current = controller

    let finished = false
    try {
      const onEvent = (event: ChatEvent) => {
        finished ||= event.type === 'done'
        dispatch(event)
      }
      await streamChat(token, conversationId, message, onEvent, controller.signal)
      if (!finished) dispatch({ type: 'error', message: 'The connection closed before the answer finished.' })
    } catch (error) {
      if (!controller.signal.aborted) fail(error)
    } finally {
      // Frees the input when the stream ended without its `done` event.
      if (!finished) dispatch({ type: 'done' })
    }
  }

  // False means the answer did not arrive and can be sent again.
  const answer = async (approvalId: string, approve: boolean) => {
    try {
      await sendApproval(token, approvalId, approve)
      dispatch({ type: 'approval_sent', approvalId })
      return true
    } catch (error) {
      const gone = error instanceof ApiError && error.status === 404
      fail(error, gone ? 'This confirmation is no longer valid.' : errorText(error))
      return gone
    }
  }

  return (
    <>
      {info && <ModeBadge info={info} />}
      {infoError && <Banner banner={{ kind: 'error', text: `Could not read the assistant mode. ${infoError}` }} />}
      <Banner banner={state.banner} />
      <div className="layout">
        <main>
          <ul className="messages">
            {state.messages.map((message, index) => (
              <li key={index} className={message.role}>
                <strong>{message.role === 'user' ? 'You' : 'Assistant'}:</strong> {message.text}
              </li>
            ))}
          </ul>
          {state.pending && (
            <ConfirmCard
              key={state.pending.approvalId}
              approval={state.pending}
              onAnswer={(approve) => answer(state.pending!.approvalId, approve)}
            />
          )}
          <form onSubmit={(e) => void submit(e)}>
            <input
              aria-label="Message"
              value={draft}
              onChange={(e) => setDraft(e.target.value)}
              placeholder="Ask the assistant"
            />
            <button type="submit" disabled={state.busy || !draft.trim()}>
              Send
            </button>
          </form>
        </main>
        <TracePanel trace={state.trace} busy={state.busy} />
      </div>
    </>
  )
}
