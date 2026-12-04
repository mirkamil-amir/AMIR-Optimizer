import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { cn } from '@/lib/utils'
import { useScrollRow } from '@/lib/scroll-edges'

/**
 * Section index of a long page (AMIR-68): every `ResultSection` inside a `SectionIndexProvider` registers itself, the
 * `SectionJumpBar` lists them in page order, marks the one being read and opens a folded one when chosen. Which folded
 * sections are open is remembered per page for the browser session, so going back to a tab keeps what was opened.
 */

interface Entry { id: string; title: string; el: HTMLElement; open: () => void }

interface SectionIndexValue {
  register: (entry: Entry) => () => void
  entries: Entry[]
  /** Remembered open state of a folded section on this page, or undefined. */
  remembered: (title: string) => boolean | undefined
  remember: (title: string, open: boolean) => void
}

const SectionIndexContext = createContext<SectionIndexValue | null>(null)

const STORAGE_PREFIX = 'matrix.sections.'

function readStore(pageKey: string): Record<string, boolean> {
  try {
    return JSON.parse(sessionStorage.getItem(STORAGE_PREFIX + pageKey) ?? '{}') as Record<string, boolean>
  } catch {
    return {}
  }
}

/** Anchor id of a section title ("Risk breakdown" → "section-risk-breakdown"). */
// eslint-disable-next-line react-refresh/only-export-components
export function sectionId(title: string): string {
  return 'section-' + title.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '')
}

/**
 * `pageKey` names the page (e.g. "core", "solver") for the remembered fold state. Give the provider `key={pageKey}` when
 * the page can change under it, so the index and the remembered state start fresh.
 */
export function SectionIndexProvider({ pageKey, children }: { pageKey: string; children: ReactNode }) {
  const [entries, setEntries] = useState<Entry[]>([])
  // Read lazily on first use: the provider is keyed by page, so this is the remembered state of this page.
  const store = useRef<Record<string, boolean> | null>(null)
  const read = useCallback(() => (store.current ??= readStore(pageKey)), [pageKey])

  const register = useCallback((entry: Entry) => {
    setEntries((list) => {
      const next = [...list.filter((e) => e.id !== entry.id), entry]
      // Page order, whatever order the sections mounted in.
      return next.sort((a, b) => (a.el.compareDocumentPosition(b.el) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1))
    })
    return () => setEntries((list) => list.filter((e) => e !== entry))
  }, [])

  const remember = useCallback((title: string, open: boolean) => {
    store.current = { ...read(), [title]: open }
    try {
      sessionStorage.setItem(STORAGE_PREFIX + pageKey, JSON.stringify(store.current))
    } catch {
      /* storage unavailable: the state lasts until the page changes */
    }
  }, [pageKey, read])

  const value = useMemo<SectionIndexValue>(() => ({
    register, entries, remember, remembered: (title) => read()[title],
  }), [register, entries, remember, read])

  return <SectionIndexContext.Provider value={value}>{children}</SectionIndexContext.Provider>
}

/**
 * State of one section: open/closed (folded sections start with `defaultOpen` or what was remembered) and its place in
 * the index. Works without a provider too (no index, nothing remembered).
 */
// eslint-disable-next-line react-refresh/only-export-components
export function useSectionEntry(title: string, collapsible: boolean, defaultOpen: boolean) {
  const index = useContext(SectionIndexContext)
  const [open, setOpenState] = useState(() => !collapsible || (index?.remembered(title) ?? defaultOpen))
  const ref = useRef<HTMLElement>(null)
  const id = sectionId(title)
  const setOpen = useCallback((next: boolean) => {
    setOpenState(next)
    index?.remember(title, next)
  }, [index, title])
  const register = index?.register
  useEffect(() => {
    if (!register || !ref.current) return
    return register({ id, title, el: ref.current, open: () => setOpenState(true) })
  }, [register, id, title])
  return { id, open: collapsible ? open : true, setOpen, ref }
}

/**
 * Text links to the page's sections, sticky under the app header. Shown when the page has at least three sections.
 * The section being read is marked (`aria-current`); choosing a folded one opens it first.
 */
export function SectionJumpBar() {
  const entries = useContext(SectionIndexContext)?.entries
  return entries && entries.length >= 3 ? <JumpBarRow entries={entries} /> : null
}

function JumpBarRow({ entries }: { entries: Entry[] }) {
  const [current, setCurrent] = useState<string | undefined>()
  const rowRef = useRef<HTMLElement>(null)
  useScrollRow(rowRef, current)

  useEffect(() => {
    // The section being read: the last one whose top has passed the upper third of the window (the first one at the top
    // of the page). Measured once per frame while scrolling; React state changes only when the section changes.
    let frame = 0
    const update = () => {
      frame = 0
      const line = window.innerHeight / 3
      const passed = entries.filter((e) => e.el.getBoundingClientRect().top <= line)
      setCurrent((passed.at(-1) ?? entries[0]).id)
    }
    const onScroll = () => { if (!frame) frame = requestAnimationFrame(update) }
    update()
    window.addEventListener('scroll', onScroll, { passive: true })
    return () => { window.removeEventListener('scroll', onScroll); cancelAnimationFrame(frame) }
  }, [entries])

  return (
    <nav ref={rowRef} aria-label="On this page"
      className="nav-scroll sticky top-[6.25rem] z-20 -mx-1 mb-4 overflow-x-auto border-b bg-background/90 px-1 backdrop-blur">
      <ul className="flex min-w-max gap-0.5">
        {entries.map((e) => (
          <li key={e.id}>
            <a href={`#${e.id}`} aria-current={current === e.id ? 'location' : undefined}
              onClick={(ev) => {
                ev.preventDefault()
                e.open()
                setCurrent(e.id)
                // After the section has opened, so the jump lands on its final position.
                requestAnimationFrame(() => e.el.scrollIntoView?.({ behavior: 'smooth', block: 'start' }))
              }}
              className={cn(
                'inline-flex border-b-2 px-2.5 py-1.5 text-xs whitespace-nowrap transition-colors focus-visible:rounded-t-md focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none focus-visible:ring-inset',
                current === e.id ? 'border-primary font-semibold text-foreground' : 'border-transparent text-muted-foreground hover:text-foreground',
              )}>
              {e.title}
            </a>
          </li>
        ))}
      </ul>
    </nav>
  )
}
