import type { Confirmation, TraceEntry } from '../chatReducer'

const labels: Record<string, string> = {
  search_catalog: 'Searched the catalog',
  get_order: 'Looked up an order',
  find_orders: 'Searched orders',
  find_stuck_orders: 'Searched stuck orders',
  get_buyer_summary: 'Looked up a buyer',
  cancel_order: 'Cancel order',
}

export const toolLabel = (name: string) => (Object.hasOwn(labels, name) ? labels[name] : name)

/** " #9002" when the call names an order, else nothing. */
export function orderRef(args: Record<string, unknown>): string {
  // Only the argument the host reads, and only the model's own key.
  const id = Object.hasOwn(args, 'order_id') ? args.order_id : undefined
  return typeof id === 'number' || typeof id === 'string' ? ` #${id}` : ''
}

/**
 * A confirmed call gets the server's question as its first result, then the outcome. The server never
 * succeeds without asking, so a lone successful result of a confirmed call is the question too.
 */
export function splitResults({ decision, results }: TraceEntry) {
  const asked = decision === 'approved' && results.length > 0 && (results.length > 1 || results[0].ok)
  return { question: asked ? results[0] : undefined, outcome: results.slice(asked ? 1 : 0).at(-1) }
}

export type CallStatus = 'ok' | 'denied' | 'failed' | 'waiting' | 'unknown'

/** `active`: the call is the newest one of a turn that is still running. */
export function callStatus(entry: TraceEntry, active: boolean): CallStatus {
  if (entry.decision === 'denied') return 'denied'

  const { outcome } = splitResults(entry)
  if (outcome) return outcome.ok ? 'ok' : 'failed'
  return active ? 'waiting' : 'unknown'
}

export function confirmationSummary({ tool, arguments: args, outcome }: Confirmation): string {
  const cancel = tool === 'cancel_order'
  const order = orderRef(args) ? `order${orderRef(args)}` : 'the order'

  switch (outcome) {
    case 'approved':
      return cancel ? `You approved cancelling ${order}` : `You approved ${toolLabel(tool)}`
    case 'rejected':
      return cancel ? `You kept ${order}` : `You rejected ${toolLabel(tool)}`
    case 'expired':
      return `Confirmation expired — nothing was ${cancel ? 'cancelled' : 'changed'}`
    default:
      return 'Confirmation closed without a recorded answer'
  }
}
