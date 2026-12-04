import { useEffect, type RefObject } from 'react'

/**
 * Marks a horizontally scrolling row (tab bars, `.nav-scroll`) with `data-more-left` / `data-more-right` while content is
 * hidden on that side; CSS fades that edge, so a cut-off tab row says it scrolls (AMIR-68). Set imperatively (no React
 * state per scroll event). Returns the detach function.
 */
export function attachScrollEdges(el: HTMLElement): () => void {
  const update = () => {
    const left = el.scrollLeft > 1
    const right = el.scrollLeft + el.clientWidth < el.scrollWidth - 1
    el.toggleAttribute('data-more-left', left)
    el.toggleAttribute('data-more-right', right)
  }
  update()
  el.addEventListener('scroll', update, { passive: true })
  const observer = typeof ResizeObserver === 'undefined' ? undefined : new ResizeObserver(update)
  observer?.observe(el)
  if (el.firstElementChild) observer?.observe(el.firstElementChild)
  return () => {
    el.removeEventListener('scroll', update)
    observer?.disconnect()
  }
}

/** `attachScrollEdges` for a row, and the selected entry (`[aria-current]`) scrolled into view whenever `key` changes. */
export function useScrollRow(ref: RefObject<HTMLElement | null>, key?: unknown) {
  useEffect(() => (ref.current ? attachScrollEdges(ref.current) : undefined), [ref])
  useEffect(() => {
    const row = ref.current
    const active = row?.querySelector<HTMLElement>('[aria-current]')
    if (row && active) revealInRow(row, active)
  }, [ref, key])
}

/**
 * Scrolls only the row sideways until `item` is visible. Never `scrollIntoView`: that also scrolls the window, which
 * cancels a smooth jump to a section that is running at the same time (the jump bar marks sections while the page moves).
 */
export function revealInRow(row: HTMLElement, item: HTMLElement, margin = 24) {
  const r = row.getBoundingClientRect()
  const a = item.getBoundingClientRect()
  if (a.left < r.left) row.scrollLeft -= r.left - a.left + margin
  else if (a.right > r.right) row.scrollLeft += a.right - r.right + margin
}
