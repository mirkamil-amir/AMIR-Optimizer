import { useCallback } from 'react'
import { useLocation } from 'react-router'
import { navPath, type NavOriginState } from './navigation'

/**
 * Link props for a stock page that remember the area it is opened from, so the navigation keeps highlighting that area
 * (Radar, Wire, …) instead of Forge and View (AMIR-55). From one stock page to the next the original area is kept.
 */
export function useStockLink(): (symbol: string) => { to: string; state: NavOriginState } {
  const location = useLocation()
  const navFrom = navPath(location.pathname, location.state)
  return useCallback((symbol: string) => ({ to: `/stocks/${encodeURIComponent(symbol)}`, state: { navFrom } }), [navFrom])
}
