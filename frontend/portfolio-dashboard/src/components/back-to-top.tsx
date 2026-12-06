import { useEffect, useState } from 'react'
import { ArrowUp } from 'lucide-react'
import { cn } from '@/lib/utils'

/** How far down (px) the page must be scrolled before the button appears – about one screen. */
const SHOW_AFTER = 600

/**
 * Back to top (owner, 2026-12-05): a round button fixed at the right edge that appears once a long page is scrolled down
 * and scrolls it back to the top – smoothly, or at once with reduced motion. The arrow is the control itself (no
 * decorative icon); its name shows on hover and focus.
 */
export function BackToTop() {
  const [shown, setShown] = useState(false)
  useEffect(() => {
    const update = () => setShown(window.scrollY > SHOW_AFTER)
    update()
    window.addEventListener('scroll', update, { passive: true })
    return () => window.removeEventListener('scroll', update)
  }, [])
  const toTop = () => {
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    window.scrollTo({ top: 0, behavior: reduce ? 'auto' : 'smooth' })
    document.getElementById('main')?.focus({ preventScroll: true })
  }
  return (
    <button
      type="button"
      onClick={toTop}
      aria-label="Back to top"
      title="Back to top"
      tabIndex={shown ? 0 : -1}
      aria-hidden={!shown}
      className={cn(
        'group fixed right-4 bottom-6 z-40 flex h-10 items-center gap-2 rounded-full border bg-background/90 px-3 text-sm shadow-md backdrop-blur',
        'transition-all duration-200 hover:bg-muted focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring/50',
        shown ? 'translate-y-0 opacity-100' : 'pointer-events-none translate-y-3 opacity-0',
      )}
    >
      <ArrowUp className="size-4" aria-hidden />
      <span className="hidden max-w-0 overflow-hidden whitespace-nowrap transition-all duration-200 group-hover:max-w-24 group-focus-visible:max-w-24 sm:inline">Back to top</span>
    </button>
  )
}
