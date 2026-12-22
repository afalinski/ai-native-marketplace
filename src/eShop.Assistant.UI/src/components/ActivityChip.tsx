import type { TraceEntry } from '../chatReducer'
import { CheckIcon, ShieldIcon, SpinnerIcon, WarningIcon } from './icons'
import { orderRef, toolLabel, type CallStatus } from './toolCalls'

const icons: Record<CallStatus, () => React.ReactNode> = {
  ok: CheckIcon,
  denied: ShieldIcon,
  failed: WarningIcon,
  waiting: SpinnerIcon,
  unknown: WarningIcon,
}

interface Props {
  entry: TraceEntry
  status: CallStatus
  onOpen: () => void
}

export function ActivityChip({ entry, status, onOpen }: Props) {
  const Icon = icons[status]
  const word = status === 'failed' ? 'failed' : status === 'unknown' ? 'outcome unknown' : entry.decision

  return (
    <button type="button" className="chip" data-status={status} title="Show in activity" onClick={onOpen}>
      <Icon />
      <span>{`${toolLabel(entry.name)}${orderRef(entry.arguments)} · ${word}`}</span>
    </button>
  )
}
