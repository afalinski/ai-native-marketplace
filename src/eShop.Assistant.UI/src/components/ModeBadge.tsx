import type { Info } from '../api'

export function ModeBadge({ info }: { info: Info }) {
  const scripted = info.mode === 'scripted'

  return (
    <p className={scripted ? 'badge scripted' : 'badge'}>
      {scripted ? 'SCRIPTED demo mode: no real model answers' : `Mode: ${info.mode}`} · model: {info.model} · role:{' '}
      {info.role}
    </p>
  )
}
