/**
 * Pilot's answers are plain text with a little Markdown (D-88). This turns them into blocks the panel renders as React
 * elements – never as HTML, so nothing in a model's answer can inject markup. Supported: paragraphs, bullet and numbered
 * lists, headings written as "### …" or a whole "**…**" line, **bold** inside a line, and links to pages of the app.
 */
export type PilotBlock =
  | { kind: 'paragraph'; lines: Inline[][] }
  | { kind: 'list'; ordered: boolean; items: Inline[][] }
  | { kind: 'heading'; text: Inline[] }

export type Inline = { text: string; bold: boolean; href?: string; unverified?: true }

const BULLET = /^\s*[-*•]\s+(.*)$/
const NUMBERED = /^\s*\d+[.)]\s+(.*)$/
const HEADING = /^\s*#{1,6}\s+(.*)$/

/**
 * Links Pilot may show: only pages of this app under /portfolios/ (a result's openInApp path), written as a Markdown link
 * "[label](/portfolios/…)" or as the bare path (bold markers around it are dropped). Anything else – other sites included – stays text.
 */
const APP_PATH = String.raw`\/portfolios\/[0-9a-fA-F-]{36}(?:\/[A-Za-z0-9-]+)*`
const LINK = new RegExp(String.raw`\[([^\]\n]+)\]\((${APP_PATH})\)|(?<![\w/*])(?:\*\*)?(${APP_PATH})(?:\*\*)?`, 'g')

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
  for (const r of results) for (const m of (r ?? '').matchAll(new RegExp(APP_PATH, 'g'))) paths.add(m[0])
  return paths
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
    const href = m[2] ?? m[3]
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
