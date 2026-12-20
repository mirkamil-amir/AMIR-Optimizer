import { createContext, useContext, useEffect, useRef, useState, type CSSProperties, type FormEvent, type KeyboardEvent, type PointerEvent as ReactPointerEvent, type ReactNode } from 'react'
import { clampPilotWidth, PILOT_WIDTH_DEFAULT, PILOT_WIDTH_MIN, pilotWidthMax, storedPilotWidth, storePilotWidth } from '@/lib/pilot-width'
import { Link } from 'react-router'
import { cn } from 'cn'
import { Button } from '@/components/ui/button'
import { Notice } from '@/components/common'
import { WorkingPanel } from '@/components/matrix-loader'
import { useAuth } from '@/lib/auth'
import { errorMessage } from '@/lib/api'
import { money, relativeTime } from '@/lib/format'
import { appPaths, choiceReply, parseChoices, pilotBlocks, prettyToolResult, type Inline, type PilotChoices } from '@/lib/pilot-text'
import {
  useDecidePilotAction, useDeletePilotConversation, usePilotConversation, usePilotConversations, usePilotProgress, usePilotStatus,
  useSendPilotMessage, useStopPilot,
} from '@/lib/queries'
import type { PilotAction, PilotMessage, PilotUsageToday } from '@/lib/types'
import { PilotActionCard } from '@/components/pilot-action-card'

/**
 * Matrix Pilot, the chat copilot (D-88): a panel docked on the right that stays open while the user moves through the app.
 * Administrators, or every approved user once it is opened (`Pilot:Access`, AMIR-77; the API enforces it). Pilot reads the app's data through tools; every answer is AI-written.
 */
interface PilotState {
  open: boolean
  setOpen: (open: boolean) => void
  conversationId: string | null
  setConversationId: (id: string | null) => void
  /** Panel width in px on screens from 640 px (AMIR-78; the user drags its left edge). */
  width: number
  setWidth: (width: number) => void
}

const PilotContext = createContext<PilotState | null>(null)
const STORE = 'matrix.pilot'

function stored(): { open: boolean; conversationId: string | null } {
  try {
    const v = JSON.parse(sessionStorage.getItem(STORE) ?? '{}') as { open?: boolean; conversationId?: string | null }
    return { open: !!v.open, conversationId: v.conversationId ?? null }
  } catch {
    return { open: false, conversationId: null }
  }
}

export function PilotProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState(stored)
  const [width, setWidth] = useState(storedPilotWidth)
  const [viewport, setViewport] = useState(() => window.innerWidth)
  useEffect(() => {
    const onResize = () => setViewport(window.innerWidth)
    window.addEventListener('resize', onResize)
    return () => window.removeEventListener('resize', onResize)
  }, [])
  useEffect(() => { sessionStorage.setItem(STORE, JSON.stringify(state)) }, [state])
  useEffect(() => { storePilotWidth(width) }, [width])
  const value: PilotState = {
    open: state.open,
    conversationId: state.conversationId,
    setOpen: (open) => setState((s) => ({ ...s, open })),
    setConversationId: (conversationId) => setState((s) => ({ ...s, conversationId })),
    width: clampPilotWidth(width, viewport),
    setWidth: (w) => setWidth(clampPilotWidth(w, window.innerWidth)),
  }
  return <PilotContext.Provider value={value}>{children}</PilotContext.Provider>
}

export function usePilot(): PilotState {
  const ctx = useContext(PilotContext)
  if (!ctx) throw new Error('usePilot outside PilotProvider')
  return ctx
}

/** Header control: opens and closes the panel (users who may use Pilot). */
export function PilotButton() {
  const { canUsePilot } = useAuth()
  const { open, setOpen } = usePilot()
  if (!canUsePilot) return null
  return (
    <Button size="sm" variant={open ? 'default' : 'outline'} aria-expanded={open} aria-controls="pilot-panel"
      title="Matrix Pilot: chat with an AI copilot that reads the app's data for you" onClick={() => setOpen(!open)}>
      Pilot
    </Button>
  )
}

/** Leaves room for the open panel on wide screens, so the page stays usable next to it. */
export function PilotContentShift({ className, children }: { className?: string; children: ReactNode }) {
  const { canUsePilot } = useAuth()
  const { open, width } = usePilot()
  const shift = canUsePilot && open
  return (
    <div className={cn(className, shift && 'xl:pr-[var(--pilot-w)]')} style={shift ? ({ '--pilot-w': `${width}px` } as CSSProperties) : undefined}>
      {children}
    </div>
  )
}

const EXAMPLES = [
  'What is in my portfolios?',
  'Find large European technology stocks with stored prices',
  'How did Apple’s price develop over the last year?',
  'What are the latest news about my watchlist?',
  'Run a minimum-variance optimization of my first portfolio and backtest it over three years',
]

export function PilotPanel() {
  const { canUsePilot } = useAuth()
  const { open, setOpen, setConversationId, width } = usePilot()
  const [showChats, setShowChats] = useState(false)
  const status = usePilotStatus(canUsePilot && open)

  useEffect(() => {
    if (!open) return
    const onKey = (e: globalThis.KeyboardEvent) => { if (e.key === 'Escape' && !e.defaultPrevented) setOpen(false) }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open, setOpen])

  if (!canUsePilot || !open) return null
  const s = status.data
  return (
    <aside id="pilot-panel" aria-label="Matrix Pilot" style={{ '--pilot-w': `${width}px` } as CSSProperties}
      className="fixed inset-y-0 right-0 z-40 flex w-full flex-col border-l bg-background shadow-xl sm:w-[var(--pilot-w)]">
      <ResizeHandle />
      <div className="flex items-start gap-2 border-b px-4 py-3">
        <div className="min-w-0 flex-1">
          <h2 className="heading-display text-lg">Matrix Pilot</h2>
          <p className="text-xs text-muted-foreground">
            {!s ? 'Checking the model…' : s.isTestScript ? 'Test script – not an AI' : s.available ? `AI copilot · ${s.model}` : 'Not configured'}
            {' · changes nothing without your confirmation'}
          </p>
        </div>
        <Button size="sm" variant="ghost" onClick={() => { setConversationId(null); setShowChats(false) }}>New chat</Button>
        <Button size="sm" variant={showChats ? 'secondary' : 'ghost'} aria-pressed={showChats} onClick={() => setShowChats(!showChats)}>Chats</Button>
        <Button size="sm" variant="ghost" onClick={() => setOpen(false)}>Close</Button>
      </div>
      {showChats
        ? <ChatList onOpen={(id) => { setConversationId(id); setShowChats(false) }} />
        : <Chat available={!!s?.available} reason={s?.reason ?? null} usage={s?.usage ?? null} />}
    </aside>
  )
}

/**
 * The panel's left edge: drag it to make the chat wider or narrower (AMIR-78); arrow keys do the same when it has focus,
 * a double click restores the default. Screens from 640 px; on phones the panel fills the screen.
 */
function ResizeHandle() {
  const { width, setWidth } = usePilot()
  const dragging = useRef(false)
  const onPointerDown = (e: ReactPointerEvent<HTMLDivElement>) => {
    if (e.button !== 0) return
    dragging.current = true
    e.currentTarget.setPointerCapture?.(e.pointerId)
    document.body.style.userSelect = 'none'
    e.preventDefault()
  }
  const onPointerMove = (e: ReactPointerEvent<HTMLDivElement>) => {
    if (dragging.current) setWidth(window.innerWidth - e.clientX)
  }
  const end = (e: ReactPointerEvent<HTMLDivElement>) => {
    if (!dragging.current) return
    dragging.current = false
    document.body.style.userSelect = ''
    if (e.currentTarget.hasPointerCapture?.(e.pointerId)) e.currentTarget.releasePointerCapture(e.pointerId)
  }
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const step = e.shiftKey ? 64 : 16
    if (e.key === 'ArrowLeft') setWidth(width + step)
    else if (e.key === 'ArrowRight') setWidth(width - step)
    else if (e.key === 'Home') setWidth(PILOT_WIDTH_MIN)
    else if (e.key === 'End') setWidth(pilotWidthMax(window.innerWidth))
    else return
    e.preventDefault()
  }
  return (
    <div role="separator" aria-orientation="vertical" aria-label="Resize Pilot" tabIndex={0}
      aria-valuenow={width} aria-valuemin={PILOT_WIDTH_MIN} aria-valuemax={pilotWidthMax(window.innerWidth)}
      title="Drag to resize · double-click for the default width"
      onPointerDown={onPointerDown} onPointerMove={onPointerMove} onPointerUp={end} onPointerCancel={end} onKeyDown={onKeyDown}
      onDoubleClick={() => setWidth(PILOT_WIDTH_DEFAULT)}
      className="absolute inset-y-0 -left-1 z-10 hidden w-2 cursor-col-resize touch-none outline-none hover:bg-primary/25 focus-visible:bg-primary/40 sm:block" />
  )
}

/**
 * The cards still waiting for the owner's click in this chat (AMIR-78), above the message box so they cannot scroll out of
 * sight. Each has the same buttons as its card; "Show card" scrolls to the full card with every detail.
 */
function WaitingCards({ actions, busy }: { actions: PilotAction[]; busy: boolean }) {
  const decide = useDecidePilotAction()
  const waiting = actions.filter((a) => a.status === 'Pending') // the server reports a card past its 24 hours as Expired
  if (waiting.length === 0) return null
  return (
    <section aria-label="Waiting for you" className="max-h-56 space-y-2 overflow-y-auto border-t bg-muted/40 px-3 py-2">
      <p className="text-[11px] font-medium uppercase tracking-wide text-muted-foreground">
        Waiting for you · {waiting.length} card{waiting.length === 1 ? '' : 's'} – nothing happens until you press the button
      </p>
      {waiting.map((a) => (
        <div key={a.id} className="space-y-1.5 rounded-md border bg-card px-2.5 py-2 text-xs">
          <p className="font-medium">{a.title}</p>
          <div className="flex flex-wrap gap-1.5">
            <Button size="sm" className="h-7" disabled={busy || decide.isPending} onClick={() => decide.mutate({ actionId: a.id, confirm: true })}>
              {a.confirmLabel}
            </Button>
            <Button size="sm" variant="outline" className="h-7" disabled={busy || decide.isPending} onClick={() => decide.mutate({ actionId: a.id, confirm: false })}>
              Decline
            </Button>
            <Button size="sm" variant="ghost" className="h-7"
              onClick={() => document.getElementById(`pilot-action-${a.id}`)?.scrollIntoView?.({ behavior: 'smooth', block: 'start' })}>
              Show card
            </Button>
          </div>
        </div>
      ))}
      {decide.isError && <Notice level="warning" title="The action did not run">{errorMessage(decide.error)}</Notice>}
    </section>
  )
}

function ChatList({ onOpen }: { onOpen: (id: string) => void }) {
  const { conversationId, setConversationId } = usePilot()
  const list = usePilotConversations()
  const remove = useDeletePilotConversation()
  if (list.isLoading) return <p className="p-4 text-sm text-muted-foreground">Loading chats…</p>
  if (!list.data?.length) return <p className="p-4 text-sm text-muted-foreground">No chats yet.</p>
  return (
    <ul className="flex-1 divide-y overflow-y-auto" aria-label="Your Pilot chats">
      {list.data.map((c) => (
        <li key={c.id} className={cn('flex items-center gap-2 px-4 py-2', c.id === conversationId && 'bg-muted/60')}>
          <button type="button" className="min-w-0 flex-1 text-left" onClick={() => onOpen(c.id)}>
            <span className="block truncate text-sm font-medium">{c.title}</span>
            <span className="text-xs text-muted-foreground">{relativeTime(c.updatedAtUtc)} · {c.messages} message{c.messages === 1 ? '' : 's'}</span>
          </button>
          <Button size="sm" variant="ghost" className="text-destructive hover:text-destructive" aria-label={`Delete chat ${c.title}`}
            disabled={remove.isPending}
            onClick={() => remove.mutate(c.id, { onSuccess: () => { if (c.id === conversationId) setConversationId(null) } })}>
            Delete
          </Button>
        </li>
      ))}
    </ul>
  )
}

function Chat({ available, reason, usage }: { available: boolean; reason: string | null; usage: PilotUsageToday | null }) {
  const { conversationId, setConversationId } = usePilot()
  const conversation = usePilotConversation(conversationId)
  const send = useSendPilotMessage()
  const [text, setText] = useState('')
  const [pending, setPending] = useState<string | null>(null)
  const end = useRef<HTMLDivElement>(null)
  const messages = conversation.data?.messages ?? []

  useEffect(() => { end.current?.scrollIntoView?.({ block: 'end' }) }, [messages.length, pending])

  const submit = (value: string) => {
    const t = value.trim()
    if (!t || send.isPending) return
    setPending(t)
    setText('')
    send.mutate({ conversationId, text: t }, {
      onSuccess: (c) => setConversationId(c.id),
      onError: () => setText(t),
      onSettled: () => setPending(null),
    })
  }
  const onSubmit = (e: FormEvent) => { e.preventDefault(); submit(text) }
  const onKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) { e.preventDefault(); submit(text) }
  }

  return (
    <>
      <div className="flex-1 space-y-3 overflow-y-auto px-4 py-3" aria-live="polite">
        {!available && reason && <Notice level="warning" title="Pilot is not available">{reason}</Notice>}
        {!conversationId && !pending && (
          <div className="space-y-3 text-sm">
            <p>Ask about your portfolios, saved optimizations, stocks, ETFs, indexes, prices and news, or let Pilot run, backtest and compare
              optimizations. Pilot looks the figures up in Matrix and
              shows which tools it used.</p>
            <p className="text-xs text-muted-foreground">Answers are written by an AI and can be wrong – check the figures in the app. Not investment advice.
              What Pilot runs is an unsaved draft. Pilot can prepare saving it, a new portfolio, a comparison, a trade proposal or simulated
              trades – each waits on a card until you confirm it; nothing happens before.</p>
            <div className="flex flex-col items-start gap-1.5">
              {EXAMPLES.map((q) => (
                <Button key={q} size="sm" variant="outline" className="h-auto whitespace-normal py-1.5 text-left" disabled={!available || send.isPending}
                  onClick={() => submit(q)}>{q}</Button>
              ))}
            </div>
          </div>
        )}
        {conversationId && conversation.isLoading && <p className="text-sm text-muted-foreground">Loading the chat…</p>}
        {conversation.isError && <Notice level="warning" title="This chat could not be loaded">{errorMessage(conversation.error)}</Notice>}
        <Messages messages={messages} actions={conversation.data?.actions ?? []} busy={send.isPending || !available} onChoose={submit} />
        {pending && <UserBubble text={pending} />}
        {send.isPending && <Working />}
        {send.isError && <Notice level="warning" title="The message was not sent">{errorMessage(send.error)}</Notice>}
        <div ref={end} />
      </div>
      <WaitingCards actions={conversation.data?.actions ?? []} busy={send.isPending} />
      <form onSubmit={onSubmit} className="flex items-end gap-2 border-t p-3">
        <label htmlFor="pilot-input" className="sr-only">Message to Pilot</label>
        <textarea id="pilot-input" value={text} onChange={(e) => setText(e.target.value)} onKeyDown={onKeyDown} rows={2} maxLength={4000}
          placeholder={available ? 'Ask Pilot… (Enter sends, Shift+Enter for a new line)' : 'Pilot is not available'} disabled={!available}
          className="min-h-[2.75rem] flex-1 resize-none rounded-md border bg-background px-3 py-2 text-sm outline-none focus-visible:ring-2 focus-visible:ring-ring" />
        <Button type="submit" disabled={!available || send.isPending || !text.trim()}>Send</Button>
      </form>
      {usage && <UsageLine usage={usage} />}
    </>
  )
}

/** Pilot's steps while it answers (polled from the server) and a Stop button (AMIR-77). */
function Working() {
  const progress = usePilotProgress(true)
  const stop = useStopPilot()
  const steps = progress.data?.steps ?? []
  const stopping = stop.isPending || stop.isSuccess || !!progress.data?.stopRequested
  return (
    <div className="space-y-2">
      <WorkingPanel title={stopping ? 'Stopping…' : 'Pilot is working'}
        detail={steps.length > 0 ? `Step ${steps.length}: ${steps[steps.length - 1].label}` : 'Looking things up in Matrix – this can take up to a minute.'} />
      {steps.length > 1 && (
        <ol className="list-decimal space-y-0.5 pl-8 text-xs text-muted-foreground" aria-label="Steps so far">
          {steps.slice(0, -1).map((s, i) => <li key={`${i}-${s.label}`}>{s.label}</li>)}
        </ol>
      )}
      <Button size="sm" variant="outline" disabled={stopping} onClick={() => stop.mutate()}>Stop</Button>
    </div>
  )
}

/** Today's use against the daily limits (UTC); a cost only when the administrator set the model's prices. */
function UsageLine({ usage }: { usage: PilotUsageToday }) {
  const parts = [
    usage.messageLimit > 0 ? `${usage.messages} of ${usage.messageLimit} messages` : `${usage.messages} messages`,
    usage.tokenLimit > 0 ? `${Math.min(100, Math.round((usage.tokens / usage.tokenLimit) * 100))} % of the daily budget` : null,
    usage.estimatedCost != null ? `about ${money(usage.estimatedCost, usage.costCurrency, { decimals: 2 })}` : null,
  ].filter(Boolean)
  return <p className="px-3 pb-2 text-[11px] text-muted-foreground">Today (UTC): {parts.join(' · ')}</p>
}

function Messages({ messages, actions, busy, onChoose }: { messages: PilotMessage[]; actions: PilotAction[]; busy: boolean; onChoose: (text: string) => void }) {
  // Choices can be picked only while they are the last question: a later message of the user answered them.
  const lastUser = messages.reduce((n, m, i) => (m.role === 'user' ? i : n), -1)
  const byCall = new Map(actions.map((a) => [a.toolCallId, a]))
  const results = new Map(messages.filter((m) => m.role === 'tool').map((m) => [m.toolCallId, m]))
  // Links only to results Pilot really got: a path the model wrote differently stays text.
  const known = appPaths(messages.filter((m) => m.role === 'tool' && !m.failed).map((m) => m.content))
  return (
    <>
      {messages.map((m, index) => {
        if (m.role === 'user') return <UserBubble key={m.id} text={m.content ?? ''} />
        if (m.role === 'tool') return null
        if (m.role === 'event') return <p key={m.id} className="rounded-md border border-dashed px-3 py-1.5 text-xs text-muted-foreground">{m.content?.replace(/ Result: \{.*$/, '').replace(/^(Matrix asked Pilot to show its question as choices\.).*$/s, '$1')}</p>
        if (m.failed) return <Notice key={m.id} level="warning" title="No answer">{m.content}</Notice>
        return (
          <div key={m.id} className="space-y-1.5">
            {m.content && (
              <div className="rounded-lg border bg-card px-3 py-2 text-sm">
                <PilotText text={m.content} known={known} />
                <p className="mt-1.5 text-[11px] text-muted-foreground">
                  {m.model?.startsWith('Mock/') ? 'Test script – not an AI' : `AI-written${m.model ? ` · ${m.model.split('/').pop()}` : ''} – check the figures`}
                </p>
              </div>
            )}
            {m.toolCalls.length > 0 && (
              <details className="text-xs text-muted-foreground">
                <summary className="cursor-pointer select-none">
                  Used: {[...new Set(m.toolCalls.map((c) => c.label))].join(', ')}
                  {(() => {
                    const failed = m.toolCalls.filter((c) => results.get(c.id)?.failed).length
                    return failed > 0 ? ` – ${failed} failed` : ''
                  })()}
                </summary>
                <div className="mt-1.5 space-y-2">
                  {m.toolCalls.map((c) => {
                    const r = results.get(c.id)
                    return (
                      <div key={c.id} className="rounded-md border bg-muted/40 p-2">
                        <p className="font-medium text-foreground">{c.label}{r?.failed ? ' – failed' : ''}</p>
                        {c.arguments && c.arguments !== '{}' && <p className="break-all font-mono">{c.arguments}</p>}
                        {r && <pre className="mt-1 max-h-48 overflow-auto whitespace-pre-wrap break-all font-mono text-[11px]">{prettyToolResult(r.content)}</pre>}
                      </div>
                    )
                  })}
                </div>
              </details>
            )}
            {m.toolCalls.map((c) => byCall.get(c.id)).filter((a) => a !== undefined)
              .map((a) => <PilotActionCard key={a.id} action={a} busy={busy} />)}
            {m.toolCalls.filter((c) => c.name === 'offer_choices' && results.get(c.id) && !results.get(c.id)!.failed)
              .map((c) => parseChoices(c.arguments)).filter((q) => q !== null)
              .map((q, i) => <ChoiceCard key={i} question={q} open={index > lastUser} busy={busy} onChoose={onChoose} />)}
          </div>
        )
      })}
    </>
  )
}

function UserBubble({ text }: { text: string }) {
  return (
    <div className="flex justify-end">
      <p className="max-w-[85%] whitespace-pre-wrap rounded-lg bg-primary px-3 py-2 text-sm text-primary-foreground">{text}</p>
    </div>
  )
}

function Line({ parts }: { parts: Inline[] }) {
  return (
    <>
      {parts.map((p, i) =>
        p.href && p.external ? (
          <span key={i}>
            <a href={p.href} target="_blank" rel="noopener noreferrer nofollow" className="font-medium text-primary underline underline-offset-2">{p.text}</a>
            <span className="text-xs text-muted-foreground"> (web: {hostOf(p.href)})</span>
          </span>
        ) : p.href ? (
          <Link key={i} to={p.href} className="font-medium text-primary underline underline-offset-2">{p.text}</Link>
        ) : p.unverified ? (
          <span key={i}>
            {p.text} <span className="text-xs text-muted-foreground">(link left out: it does not match a result Pilot got)</span>
          </span>
        ) : p.bold ? (
          <strong key={i}>{p.text}</strong>
        ) : (
          <span key={i}>{p.text}</span>
        ),
      )}
    </>
  )
}

/** Pilot's text as React elements (never HTML). */
export function PilotText({ text, known }: { text: string; known?: Set<string> }) {
  return (
    <div className="space-y-2">
      {pilotBlocks(text, known).map((b, i) => {
        if (b.kind === 'heading') return <p key={i} className="font-semibold"><Line parts={b.text} /></p>
        if (b.kind === 'list') {
          const List = b.ordered ? 'ol' : 'ul'
          return (
            <List key={i} className={cn('space-y-0.5 pl-5', b.ordered ? 'list-decimal' : 'list-disc')}>
              {b.items.map((item, j) => <li key={j}><Line parts={item} /></li>)}
            </List>
          )
        }
        return <p key={i}>{b.lines.map((l, j) => <span key={j}>{j > 0 && <br />}<Line parts={l} /></span>)}</p>
      })}
    </div>
  )
}

/** The site of a web link, shown next to it so the owner sees where it leads. */
function hostOf(url: string): string {
  try { return new URL(url).host } catch { return url }
}

/**
 * A question Pilot asks with choices (AMIR-79): one click sends a single choice; with `multiple`, tick the options and send
 * them together. The pick is sent as the user's own message – it never confirms a prepared card. Only the latest question,
 * not yet answered, can be used.
 */
function ChoiceCard({ question, open, busy, onChoose }: { question: PilotChoices; open: boolean; busy: boolean; onChoose: (text: string) => void }) {
  const [picked, setPicked] = useState<string[]>([])
  const disabled = !open || busy
  const toggle = (label: string) => setPicked((p) => (p.includes(label) ? p.filter((x) => x !== label) : [...p, label]))
  return (
    <section aria-label={`Pilot asks: ${question.question}`} className="rounded-lg border border-primary/40 bg-card px-3 py-2 text-sm">
      <p className="font-medium">{question.question}</p>
      {question.multiple ? (
        <fieldset className="mt-2 space-y-1.5" disabled={disabled}>
          <legend className="sr-only">{question.question} – choose one or more</legend>
          {question.options.map((o) => (
            <label key={o.label} className="flex cursor-pointer items-start gap-2 rounded-md border px-2 py-1.5 hover:bg-muted/50">
              <input type="checkbox" className="mt-0.5" checked={picked.includes(o.label)} onChange={() => toggle(o.label)} />
              <span>
                <span className="block">{o.label}</span>
                {o.detail && <span className="block text-xs text-muted-foreground">{o.detail}</span>}
              </span>
            </label>
          ))}
          <Button size="sm" className="mt-1 h-7" disabled={disabled || picked.length === 0}
            onClick={() => onChoose(choiceReply(question.options.map((o) => o.label).filter((l) => picked.includes(l))))}>
            Send {picked.length > 0 ? `${picked.length} choice${picked.length === 1 ? '' : 's'}` : 'choices'}
          </Button>
        </fieldset>
      ) : (
        <div className="mt-2 flex flex-col items-stretch gap-1.5">
          {question.options.map((o) => (
            <Button key={o.label} size="sm" variant="outline" disabled={disabled} onClick={() => onChoose(o.label)}
              className="h-auto justify-start whitespace-normal py-1.5 text-left">
              <span>
                <span className="block">{o.label}</span>
                {o.detail && <span className="block text-xs font-normal text-muted-foreground">{o.detail}</span>}
              </span>
            </Button>
          ))}
        </div>
      )}
      <p className="mt-1.5 text-[11px] text-muted-foreground">{open ? 'Or write your own answer below.' : 'Answered.'}</p>
    </section>
  )
}
