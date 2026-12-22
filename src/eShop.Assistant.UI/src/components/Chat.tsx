import { useEffect, useReducer, useRef, useState } from 'react'
import { ApiError, errorText, getInfo, sendApproval, streamChat, type Info } from '../api'
import { chatReducer, initialChatState, type ChatEvent } from '../chatReducer'
import { AppHeader } from './AppHeader'
import { Banner } from './Banner'
import { Composer } from './Composer'
import { Conversation } from './Conversation'
import { EmptyState } from './EmptyState'
import { TracePanel } from './TracePanel'
import { matchesMedia, useMediaQuery } from './useMediaQuery'
import './chat.css'

// One conversation per page session.
const conversationId = crypto.randomUUID()

const activityKey = 'activity-panel'

// Closed unless the user opened it before. Storage can be blocked, and then it starts closed.
const storedActivityOpen = () => {
  try {
    return sessionStorage.getItem(activityKey) === 'open'
  } catch {
    return false
  }
}

interface Props {
  token: string
  onUnauthorized: () => void
  onSignOut?: () => void
}

export function Chat({ token, onUnauthorized, onSignOut }: Props) {
  const [state, dispatch] = useReducer(chatReducer, initialChatState)
  const [info, setInfo] = useState<Info | null>(null)
  const [infoError, setInfoError] = useState<string | null>(null)
  const [activityOpen, setActivityOpen] = useState(storedActivityOpen)
  const [selected, setSelected] = useState<number | null>(null)
  const narrow = useMediaQuery('(max-width: 899px)')
  const stream = useRef<AbortController | null>(null)
  const composer = useRef<HTMLTextAreaElement>(null)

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

  const send = async (message: string) => {
    if (state.busy) return

    dispatch({ type: 'user_message', text: message })
    composer.current?.focus()

    stream.current?.abort()
    const controller = new AbortController()
    stream.current = controller

    let finished = false
    try {
      const onEvent = (event: ChatEvent) => {
        finished ||= event.type === 'done'
        // The card must not wait behind the drawer.
        if (event.type === 'confirm_required' && matchesMedia('(max-width: 899px)')) setActivityOpen(false)
        dispatch(event)
      }
      await streamChat(token, conversationId, message, onEvent, controller.signal)
      if (!finished && !controller.signal.aborted) {
        dispatch({ type: 'error', message: 'The connection closed before the answer finished.' })
      }
    } catch (error) {
      if (!controller.signal.aborted) fail(error)
    } finally {
      // Frees the input when the stream ended without its `done` event.
      if (!finished && stream.current === controller) dispatch({ type: 'done' })
    }
  }

  // The answered card goes away, so the keyboard goes back to the composer. A newer card keeps it.
  const focusAfterAnswer = () => {
    const active = document.activeElement
    if (!active?.closest('.confirm') || active.matches(':disabled')) composer.current?.focus()
  }

  // False means the answer did not arrive and can be sent again.
  const answer = async (approvalId: string, approve: boolean) => {
    try {
      await sendApproval(token, approvalId, approve)
      dispatch({ type: 'approval_sent', approvalId, approve })
      focusAfterAnswer()
      return true
    } catch (error) {
      const gone = error instanceof ApiError && error.status === 404
      fail(error, gone ? 'This confirmation is no longer valid.' : errorText(error))
      if (gone) focusAfterAnswer()
      return gone
    }
  }

  // The user's own choice is remembered; closing the drawer for a confirmation card is not one.
  const chooseActivity = (open: boolean) => {
    setActivityOpen(open)
    try {
      sessionStorage.setItem(activityKey, open ? 'open' : 'closed')
    } catch {
      // Not remembered, that is all.
    }
  }

  const toggleActivity = () => {
    setSelected(null)
    chooseActivity(!activityOpen)
  }

  const openActivity = (index: number) => {
    setSelected(index)
    chooseActivity(true)
  }

  return (
    <div className="shell">
      <AppHeader info={info} activityOpen={activityOpen} onToggleActivity={toggleActivity} onSignOut={onSignOut} />
      <div className="workspace">
        <main className="chat">
          <div className="toasts">
            {infoError && (
              <Banner
                banner={{ kind: 'error', text: `Could not read the assistant mode. ${infoError}` }}
                onDismiss={() => setInfoError(null)}
              />
            )}
            <Banner banner={state.banner} onDismiss={() => dispatch({ type: 'dismiss_banner' })} />
          </div>
          <Conversation
            state={state}
            empty={
              <EmptyState role={info?.role ?? (infoError ? 'customer' : null)} onPick={(text) => void send(text)} />
            }
            onAnswer={answer}
            onOpenActivity={openActivity}
          />
          <Composer
            inputRef={composer}
            maxLength={info?.maxMessageChars}
            busy={state.busy}
            onSend={(text) => void send(text)}
            onStop={() => {
              stream.current?.abort()
              composer.current?.focus()
            }}
          />
        </main>
        {activityOpen && (
          <>
            {narrow && <div className="backdrop" onClick={() => chooseActivity(false)} />}
            <TracePanel
              trace={state.trace}
              busy={state.busy}
              selected={selected}
              drawer={narrow}
              onClose={() => chooseActivity(false)}
            />
          </>
        )}
      </div>
    </div>
  )
}
