import { describe, expect, it } from 'vitest'
import { appPaths, inline, pilotBlocks, prettyToolResult } from './pilot-text'

describe('pilot text', () => {
  it('splits paragraphs, bullet and numbered lists and headings', () => {
    const blocks = pilotBlocks('### Your portfolios\nYou have two.\nBoth in USD.\n\n- Growth\n- Income\n1. First\n2. Second\nDone.')
    expect(blocks.map((b) => b.kind)).toEqual(['heading', 'paragraph', 'list', 'list', 'paragraph'])
    expect(blocks[1]).toMatchObject({ kind: 'paragraph', lines: [[{ text: 'You have two.' }], [{ text: 'Both in USD.' }]] })
    expect(blocks[2]).toMatchObject({ kind: 'list', ordered: false, items: [[{ text: 'Growth' }], [{ text: 'Income' }]] })
    expect(blocks[3]).toMatchObject({ kind: 'list', ordered: true })
  })

  it('marks bold text and leaves an unmatched marker as text', () => {
    expect(inline('Apple (**AAPL**) rose')).toEqual([
      { text: 'Apple (', bold: false }, { text: 'AAPL', bold: true }, { text: ') rose', bold: false },
    ])
    expect(inline('2 ** 3')).toEqual([{ text: '2 ** 3', bold: false }])
  })

  it('links pages of the app only, never other sites', () => {
    const id = '0f8fad5b-d9cb-469f-a165-70867728950e'
    const path = `/portfolios/${id}/optimize/${id}`
    expect(inline(`Open the [**result**](${path}) to save it.`)).toEqual([
      { text: 'Open the ', bold: false }, { text: 'result', bold: false, href: path }, { text: ' to save it.', bold: false },
    ])
    expect(inline(`Draft: ${path}.`)).toEqual([
      { text: 'Draft: ', bold: false }, { text: 'Open in Matrix', bold: false, href: path }, { text: '.', bold: false },
    ])
    // A bold path (as a real model wrote it) becomes a link without stray markers.
    expect(inline(`Open it here: **${path}**`)).toEqual([
      { text: 'Open it here: ', bold: false }, { text: 'Open in Matrix', bold: false, href: path },
    ])
    // Only paths that occur in a tool result are linked; a garbled id (seen in a live answer) stays text.
    const known = appPaths([JSON.stringify({ openInApp: path }), null])
    const garbled = `/portfolios/${id.slice(0, 19)}8fc1-d48bee6d4c9b/optimize/${id}`
    expect(inline(`[Open it](${path})`, known)).toEqual([{ text: 'Open it', bold: false, href: path }])
    expect(inline(`[Open it](${garbled})`, known)).toEqual([{ text: 'Open it', bold: false, unverified: true }])
    expect(pilotBlocks(`- ${garbled}`, known)[0]).toMatchObject({ kind: 'list', items: [[{ text: 'Open in Matrix', unverified: true }]] })
    for (const outside of ['[click](https://evil.example/portfolios/x)', '[x](//evil.example)', 'https://evil.example' + path, '[x](javascript:alert(1))'])
      expect(inline(outside).some((p) => p.href)).toBe(false)
  })

  it('treats a whole bold line as a heading', () => {
    expect(pilotBlocks('**Summary:**\ntext')[0]).toMatchObject({ kind: 'heading', text: [{ text: 'Summary:' }] })
  })

  it('never turns markup into anything but text', () => {
    const [block] = pilotBlocks('<img src=x onerror=alert(1)>')
    expect(block).toMatchObject({ kind: 'paragraph', lines: [[{ text: '<img src=x onerror=alert(1)>', bold: false }]] })
  })

  it('pretty-prints JSON tool results and keeps other text', () => {
    expect(prettyToolResult('{"a":1}')).toBe('{\n  "a": 1\n}')
    expect(prettyToolResult('plain')).toBe('plain')
    expect(prettyToolResult(null)).toBe('')
  })
})

describe('web links (AMIR-79)', () => {
  const result = JSON.stringify({ answer: 'x', sources: [{ title: 'Nvidia', url: 'https://example.com/nvidia' }, { title: 'bad', url: 'javascript:alert(1)' }] })

  it('links a web page only when a search_web result cited it', () => {
    const known = appPaths([result])
    expect(known.has('https://example.com/nvidia')).toBe(true)
    expect([...known].some((u) => u.startsWith('javascript'))).toBe(false)
    const parts = inline('See [Nvidia profile](https://example.com/nvidia) and [other](https://evil.example/x).', known)
    expect(parts).toContainEqual({ text: 'Nvidia profile', bold: false, href: 'https://example.com/nvidia', external: true })
    expect(parts).toContainEqual({ text: 'other', bold: false, unverified: true })
  })
})

describe('bare web addresses (AMIR-79)', () => {
  it('links a cited address by its site, leaves others as text', () => {
    const known = appPaths([JSON.stringify({ sources: [{ url: 'https://www.sec.gov/a.htm' }] })])
    expect(inline('Source: https://www.sec.gov/a.htm.', known)).toEqual([
      { text: 'Source: ', bold: false }, { text: 'www.sec.gov', bold: false, href: 'https://www.sec.gov/a.htm', external: true }, { text: '.', bold: false },
    ])
    expect(inline('See https://other.example/x', known).some((p) => p.href)).toBe(false)
  })
})
