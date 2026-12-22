import type { Info } from '../api'
import { ActivityIcon, LogoIcon, SignOutIcon } from './icons'
import { ModeBadge } from './ModeBadge'
import './header.css'

interface Props {
  info: Info | null
  activityOpen: boolean
  onToggleActivity: () => void
  onSignOut?: () => void
}

export function AppHeader({ info, activityOpen, onToggleActivity, onSignOut }: Props) {
  return (
    <header className="app-header">
      <div className="brand">
        <LogoIcon />
        <h1>AI-native Marketplace</h1>
      </div>
      {info && <ModeBadge info={info} />}
      <div className="header-actions">
        <button
          type="button"
          className="button button-neutral button-toggle"
          aria-label="Show activity"
          aria-pressed={activityOpen}
          title="Show activity"
          onClick={onToggleActivity}
        >
          <ActivityIcon />
          <span className="toggle-label">Show activity</span>
        </button>
        {info && (
          <span className="user-chip" title="Your role">
            <span className="user-dot" aria-hidden="true">
              {info.role.charAt(0).toUpperCase()}
            </span>
            <span className="wide-only">{info.role}</span>
          </span>
        )}
        {onSignOut && (
          <button type="button" className="button button-ghost" aria-label="Sign out" title="Sign out" onClick={onSignOut}>
            <SignOutIcon />
            <span className="wide-only">Sign out</span>
          </button>
        )}
      </div>
    </header>
  )
}
