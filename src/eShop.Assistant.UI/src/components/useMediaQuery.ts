import { useSyncExternalStore } from 'react'

/** False where `matchMedia` does not exist. */
export const matchesMedia = (query: string): boolean => window.matchMedia?.(query).matches ?? false

export function useMediaQuery(query: string): boolean {
  return useSyncExternalStore(
    (onChange) => {
      const list = window.matchMedia?.(query)
      list?.addEventListener('change', onChange)
      return () => list?.removeEventListener('change', onChange)
    },
    () => matchesMedia(query),
  )
}
