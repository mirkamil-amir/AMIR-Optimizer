/**
 * Pilot's answers are plain text with a little Markdown (D-88). This turns them into blocks the panel renders as React
 * elements – never as HTML, so nothing in a model's answer can inject markup. Supported: paragraphs, bullet and numbered
 * lists, headings written as "### …" or a whole "**…**" line, **bold** inside a line, and links to pages of the app.
 */
export type PilotBlock =
  | { kind: 'paragraph'; lines: Inline[][] }
  | { kind: 'list'; ordered: boolean; items: Inline[][] }
  | { kind: 'heading'; text: Inline[] }

export type Inline = { text: string; bold: boolean; href?: string; external?: true; unverified?: true }

const BULLET = /^\s*[-*•]\s+(.*)$/
const NUMBERED = /^\s*\d+[.)]\s+(.*)$/
const HEADING = /^\s*#{1,6}\s+(.*)$/

/**
 * Links Pilot may show: pages of this app under /portfolios/ (a result's openInApp path), written as a Markdown link
 * "[label](/portfolios/…)" or as the bare path (bold markers around it are dropped), and web pages a search_web result
 * cited (AMIR-79), written as "[label](https://…)". Anything else – other sites included – stays text.
 */
const APP_PATH = String.raw`\/portfolios\/[0-9a-fA-F-]{36}(?:\/[A-Za-z0-9-]+)*`
const WEB_URL = String.raw`https?:\/\/[^\s)]+`
const LINK = new RegExp(String.raw`\[([^\]\n]+)\]\((${APP_PATH})\)|\[([^\]\n]+)\]\((${WEB_URL})\)|(?<![\w(\[])(${WEB_URL})|(?<![\w/*])(?:\*\*)?(${APP_PATH})(?:\*\*)?`, 'g')

/** Splits text at **bold** markers; an unmatched marker stays as text. */
function bolds(line: string): Inline[] {
  const out: Inline[] = []
  const re = /\*\*([^*]+)\*\*/g
  let last = 0
  for (const m of line.matchAll(re)) {
    if (m.index > last) out.push({ text: line.slice(last, m.index), bold: false })
    out.push({ text: m[1], bold: true })
    last = m.index + m[0].length
  }
  if (last < line.length) out.push({ text: line.slice(last), bold: false })
  return out
}

/** The app paths that occur in the given tool results – the only ones Pilot may link to. */
export function appPaths(results: (string | null)[]): Set<string> {
  const paths = new Set<string>()
  for (const r of results) {
    for (const m of (r ?? '').matchAll(new RegExp(APP_PATH, 'g'))) paths.add(m[0])
    for (const url of webSources(r)) paths.add(url)
  }
  return paths
}

/** The web pages a search_web result cites (its `sources`), http(s) only. */
function webSources(result: string | null): string[] {
  if (!result || !result.includes('"sources"')) return []
  try {
    const parsed: unknown = JSON.parse(result)
    const sources = (parsed as { sources?: unknown }).sources
    if (!Array.isArray(sources)) return []
    return sources.map((s) => (s as { url?: unknown }).url).filter((u): u is string => typeof u === 'string' && /^https?:\/\//.test(u))
  } catch {
    return []
  }
}

/**
 * Splits a line into text, **bold** text and links to pages of the app. With `known`, a path that is not among them (a
 * model can garble an id) is not linked: it stays as its label, marked `unverified`.
 */
export function inline(line: string, known?: Set<string>): Inline[] {
  const out: Inline[] = []
  let last = 0
  for (const m of line.matchAll(LINK)) {
    if (m.index > last) out.push(...bolds(line.slice(last, m.index)))
    if (m[4]) {
      // A web page: linked only when a search_web result cited exactly this address.
      const text = m[3].replace(/\*\*/g, '')
      out.push(known?.has(m[4]) ? { text, bold: false, href: m[4], external: true } : { text, bold: false, unverified: true })
      last = m.index + m[0].length
      continue
    }
    if (m[5]) {
      // A bare web address: linked (titled by its site) only when cited; otherwise it stays plain text, as before.
      const url = m[5].replace(/[.,;:!?]+$/, '')
      const rest = m[5].slice(url.length)
      if (known?.has(url)) out.push({ text: hostOf(url), bold: false, href: url, external: true })
      else out.push({ text: url, bold: false })
      if (rest) out.push({ text: rest, bold: false })
      last = m.index + m[0].length
      continue
    }
    const href = m[2] ?? m[6]
    const text = m[2] ? m[1].replace(/\*\*/g, '') : 'Open in Matrix'
    out.push(!known || known.has(href) ? { text, bold: false, href } : { text, bold: false, unverified: true })
    last = m.index + m[0].length
  }
  if (last < line.length) out.push(...bolds(line.slice(last)))
  return out.length ? out : [{ text: '', bold: false }]
}

export function pilotBlocks(text: string, known?: Set<string>): PilotBlock[] {
  const blocks: PilotBlock[] = []
  let paragraph: Inline[][] | null = null
  let list: { ordered: boolean; items: Inline[][] } | null = null
  const flush = () => {
    if (paragraph) blocks.push({ kind: 'paragraph', lines: paragraph })
    if (list) blocks.push({ kind: 'list', ...list })
    paragraph = null
    list = null
  }
  for (const raw of text.replace(/\r\n?/g, '\n').split('\n')) {
    const line = raw.trimEnd()
    if (!line.trim()) { flush(); continue }
    const heading = HEADING.exec(line) ?? /^\s*\*\*([^*]+)\*\*:?\s*$/.exec(line)
    if (heading) { flush(); blocks.push({ kind: 'heading', text: inline(heading[1].replace(/\*\*/g, ''), known) }); continue }
    const bullet = BULLET.exec(line)
    const numbered = bullet ? null : NUMBERED.exec(line)
    if (bullet || numbered) {
      const ordered = !!numbered
      if (paragraph || (list && list.ordered !== ordered)) flush()
      list ??= { ordered, items: [] }
      list.items.push(inline((bullet ?? numbered)![1], known))
      continue
    }
    if (list) flush()
    paragraph ??= []
    paragraph.push(inline(line.trim(), known))
  }
  flush()
  return blocks
}

/** A tool result for display: pretty-printed JSON, or the text as it is. */
export function prettyToolResult(content: string | null): string {
  if (!content) return ''
  try {
    return JSON.stringify(JSON.parse(content), null, 2)
  } catch {
    return content
  }
}

function hostOf(url: string): string {
  try { return new URL(url).host } catch { return url }
}

/** A question Pilot asks with choices (offer_choices, AMIR-79). */
export interface PilotChoices { question: string; options: { label: string; detail?: string }[]; multiple: boolean }

/** The choices of an offer_choices call, or null when its arguments are not a usable question (2–6 distinct labels). */
export function parseChoices(argumentsJson: string): PilotChoices | null {
  try {
    const a = JSON.parse(argumentsJson) as { question?: unknown; options?: unknown; multiple?: unknown }
    if (typeof a.question !== 'string' || !Array.isArray(a.options)) return null
    const options = a.options
      .map((o: { label?: unknown; detail?: unknown }) => ({
        label: typeof o?.label === 'string' ? o.label.trim() : '',
        detail: typeof o?.detail === 'string' && o.detail.trim() ? o.detail.trim() : undefined,
      }))
      .filter((o) => o.label)
    if (options.length < 2 || options.length > 6) return null
    return { question: a.question.trim(), options, multiple: a.multiple === true }
  } catch {
    return null
  }
}

/** The reply a pick sends: the label, or the labels joined for several. */
export function choiceReply(labels: string[]): string {
  return labels.length === 1 ? labels[0] : `${labels.slice(0, -1).join(', ')} and ${labels[labels.length - 1]}`
}
