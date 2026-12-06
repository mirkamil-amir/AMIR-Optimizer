import { describe, expect, it } from 'vitest'
import { inline, pilotBlocks, prettyToolResult } from './pilot-text'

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
