import type { Banner as BannerContent } from '../chatReducer'
import { CloseIcon, WarningIcon } from './icons'

export function Banner({ banner, onDismiss }: { banner: BannerContent | null; onDismiss?: () => void }) {
  if (!banner) return null

  return (
    <div className={`banner banner-${banner.kind}`} role="alert">
      <WarningIcon />
      <span>{banner.kind === 'limit' ? `Limit reached: ${banner.text}` : banner.text}</span>
      {onDismiss && (
        <button type="button" className="icon-button" aria-label="Dismiss" onClick={onDismiss}>
          <CloseIcon />
        </button>
      )}
    </div>
  )
}
