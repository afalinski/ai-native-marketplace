import type { TraceEntry } from '../chatReducer'

interface Props {
  trace: TraceEntry[]
  busy: boolean
}

/**
 * A confirmed call gets the server's question as its first result, then the outcome. The server never
 * succeeds without asking, so a lone successful result of a confirmed call is the question too.
 */
function split({ decision, results }: TraceEntry) {
  const asked = decision === 'approved' && results.length > 0 && (results.length > 1 || results[0].ok)
  return { question: asked ? results[0] : undefined, outcome: results.slice(asked ? 1 : 0).at(-1) }
}

export function TracePanel({ trace, busy }: Props) {
  return (
    <aside className="trace">
      <h2>Trace</h2>
      {trace.length === 0 && <p>No tool calls yet.</p>}
      <ol>
        {trace.map((entry, index) => {
          const { question, outcome } = split(entry)
          return (
            // The list only grows, and a model may reuse a call id.
            <li key={index}>
              <strong>{entry.name}</strong> <code>{JSON.stringify(entry.arguments)}</code>
              <div>
                {entry.decision}
                {entry.layer && ` by ${entry.layer}`}
              </div>
              {question && <div className="result">Server's question: {question.text}</div>}
              <div className="result">
                {outcome
                  ? `${outcome.ok ? 'result' : 'failed'}: ${outcome.text}`
                  : entry.decision === 'denied'
                    ? 'Not run.'
                    : busy && index === trace.length - 1
                      ? 'Waiting for the result…'
                      : 'No result received: the outcome is unknown.'}
              </div>
            </li>
          )
        })}
      </ol>
    </aside>
  )
}
