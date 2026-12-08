/**
 * Width of the Matrix Pilot panel (AMIR-78): the user drags its left edge; the width is kept in this browser. Between a
 * readable minimum and a maximum that leaves room for the page (at least 320 px of it), never wider than 1000 px.
 */
export const PILOT_WIDTH_DEFAULT = 416 // 26rem, the panel's width before it could be resized
export const PILOT_WIDTH_MIN = 352
const PILOT_WIDTH_MAX = 1000
const PAGE_KEPT = 320
const KEY = 'matrix.pilot.width'

export function pilotWidthMax(viewport: number): number {
  return Math.max(PILOT_WIDTH_MIN, Math.min(PILOT_WIDTH_MAX, viewport - PAGE_KEPT))
}

export function clampPilotWidth(width: number, viewport: number): number {
  if (!Number.isFinite(width)) return Math.min(PILOT_WIDTH_DEFAULT, pilotWidthMax(viewport))
  return Math.round(Math.min(pilotWidthMax(viewport), Math.max(PILOT_WIDTH_MIN, width)))
}

export function storedPilotWidth(): number {
  try {
    const v = Number(localStorage.getItem(KEY))
    return v > 0 ? v : PILOT_WIDTH_DEFAULT
  } catch {
    return PILOT_WIDTH_DEFAULT
  }
}

export function storePilotWidth(width: number): void {
  try { localStorage.setItem(KEY, String(Math.round(width))) } catch { /* private mode: not kept */ }
}
