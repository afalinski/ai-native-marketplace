import type { Info } from '../api'

export function ModeBadge({ info }: { info: Info }) {
  return info.mode === 'scripted' ? (
    <span className="pill pill-demo" title="No real model; answers are scripted.">
      Demo mode · scripted
    </span>
  ) : (
    <span className="pill" title={`Mode: ${info.mode}`}>
      {info.model}
    </span>
  )
}
