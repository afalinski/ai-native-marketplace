import type { Banner as BannerContent } from '../chatReducer'

export function Banner({ banner }: { banner: BannerContent | null }) {
  if (!banner) return null

  return (
    <p className="banner" role="alert">
      {banner.kind === 'limit' ? `Limit reached: ${banner.text}` : banner.text}
    </p>
  )
}
