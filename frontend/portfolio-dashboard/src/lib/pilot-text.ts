/**
 * Pilot's answers are plain text with a little Markdown (D-88). This turns them into blocks the panel renders as React
 * elements – never as HTML, so nothing in a model's answer can inject markup. Supported: paragraphs, bullet and numbered
 * lists, headings written as "### …" or a whole "**…**" line, and **bold** inside a line.
 */
export type PilotBlock =
  | { kind: 'paragraph'; lines: Inline[][] }
  | { kind: 'list'; ordered: boolean; items: Inline[][] }
  | { kind: 'heading'; text: Inline[] }

export type Inline = { text: string; bold: boolean }

const BULLET = /^\s*[-*•]\s+(.*)$/
const NUMBERED = /^\s*\d+[.)]\s+(.*)$/
const HEADING = /^\s*#{1,6}\s+(.*)$/

/** Splits a line at **bold** markers; an unmatched marker stays as text. */
export function inline(line: string): Inline[] {
  const out: Inline[] = []
  const re = /\*\*([^*]+)\*\*/g
  let last = 0
  for (const m of line.matchAll(re)) {
    if (m.index > last) out.push({ text: line.slice(last, m.index), bold: false })
    out.push({ text: m[1], bold: true })
    last = m.index + m[0].length
  }
  if (last < line.length) out.push({ text: line.slice(last), bold: false })
  return out.length ? out : [{ text: '', bold: false }]
}

export function pilotBlocks(text: string): PilotBlock[] {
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
    if (heading) { flush(); blocks.push({ kind: 'heading', text: inline(heading[1].replace(/\*\*/g, '')) }); continue }
    const bullet = BULLET.exec(line)
    const numbered = bullet ? null : NUMBERED.exec(line)
    if (bullet || numbered) {
      const ordered = !!numbered
      if (paragraph || (list && list.ordered !== ordered)) flush()
      list ??= { ordered, items: [] }
      list.items.push(inline((bullet ?? numbered)![1]))
      continue
    }
    if (list) flush()
    paragraph ??= []
    paragraph.push(inline(line.trim()))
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
