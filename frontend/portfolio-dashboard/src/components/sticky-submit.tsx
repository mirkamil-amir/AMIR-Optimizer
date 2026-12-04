import { useEffect, useRef, useState, type ReactNode } from 'react'
import { cn } from '@/lib/utils'

/**
 * Keeps an optimization form's main action within reach (AMIR-68). The action stays where the owner put it – at the top of
 * the form (2026-12-03) – and `StickyActionBar`, placed at the end of the form, repeats it at the bottom of the window
 * with its status only while that top action has been scrolled past. So there is never a second Solve button on screen,
 * and the setup below can be changed and run without scrolling back.
 */

/** A ref for the original action and whether it has been scrolled past (above the window, under the sticky header). */
// eslint-disable-next-line react-refresh/only-export-components
export function useScrolledPast<T extends HTMLElement>() {
  const ref = useRef<T>(null)
  const [past, setPast] = useState(false)
  useEffect(() => {
    const el = ref.current
    if (!el || typeof IntersectionObserver === 'undefined') return
    const observer = new IntersectionObserver(([entry]) => setPast(!entry.isIntersecting && entry.boundingClientRect.top < 100),
      { rootMargin: '-100px 0px 0px 0px' })
    observer.observe(el)
    return () => observer.disconnect()
  }, [])
  return [ref, past] as const
}

/** The repeated action at the bottom of the window, with the setup status beside it. Render it as the form's last child. */
export function StickyActionBar({ status, tone = 'muted', children }: { status: ReactNode; tone?: 'muted' | 'warn' | 'ready'; children: ReactNode }) {
  return (
    <div role="region" aria-label="Run this setup"
      className="sticky bottom-3 z-20 flex flex-wrap items-center justify-between gap-2 rounded-xl border bg-background/95 p-2.5 shadow-lg backdrop-blur">
      <p className={cn('min-w-0 flex-1 text-xs', tone === 'warn' ? 'text-warn' : tone === 'ready' ? 'font-medium text-foreground' : 'text-muted-foreground')}>{status}</p>
      {children}
    </div>
  )
}
