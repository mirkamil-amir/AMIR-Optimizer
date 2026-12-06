import { useMemo } from 'react'
import { useStocksBySymbols } from '@/lib/queries'

/**
 * Company names before tickers everywhere (owner, 2026-12-04 and 2026-12-05, D-77, D-81): charts, legends, notes and
 * explanations name the company; tables show the name first and the ticker under it. The ticker stays where the name is
 * unknown (an index, a benchmark, a stock without a catalogue name).
 */
export type NameOf = (symbol: string) => string

/** Names from rows that already carry them (holdings, allocations, predictions). */
export function namesFrom(rows: { symbol: string | null; name?: string | null }[]): Map<string, string> {
  const map = new Map<string, string>()
  for (const r of rows) if (r.symbol && r.name) map.set(r.symbol.toUpperCase(), r.name)
  return map
}

/**
 * The company name of each ticker: first from `known` rows, the rest from the stock catalogue (shared, cached queries).
 * Returns the ticker itself while a name is loading or unknown.
 */
export function useCompanyNames(symbols: (string | null | undefined)[], known: { symbol: string | null; name?: string | null }[] = []): NameOf {
  const own = useMemo(() => namesFrom(known), [known])
  const missing = useMemo(
    () => [...new Set(symbols.filter((s): s is string => !!s).map((s) => s.toUpperCase()))].filter((s) => !own.has(s)).sort(),
    [symbols, own],
  )
  const catalogue = useStocksBySymbols(missing)
  return useMemo(() => {
    const all = new Map(own)
    for (const s of catalogue.items) if (s.name && !all.has(s.symbol.toUpperCase())) all.set(s.symbol.toUpperCase(), s.name)
    return (symbol: string) => all.get(symbol.toUpperCase()) ?? symbol
  }, [own, catalogue.items])
}

const escape = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')

/**
 * A note or message written by the server with tickers, with the known tickers replaced by company names. Only whole
 * tokens are replaced (not part of a word, a longer ticker or a number); single-letter tickers only when they stand like a
 * ticker – before a colon, comma, closing bracket or at the end – so the article "A" at a sentence start stays a word.
 */
export function withCompanyNames(text: string, symbols: Iterable<string>, nameOf: NameOf): string {
  const named = [...new Set(symbols)].filter((s) => s && nameOf(s) !== s).sort((a, b) => b.length - a.length)
  if (named.length === 0) return text
  const long = named.filter((s) => s.length > 1)
  const short = named.filter((s) => s.length === 1)
  let out = text
  if (long.length) {
    const re = new RegExp(`(?<![\\w.^&-])(${long.map(escape).join('|')})(?![\\w&-]|\\.\\w)`, 'g')
    out = out.replace(re, (m) => nameOf(m))
  }
  if (short.length) {
    const re = new RegExp(`(?<![\\w.^&-])(${short.map(escape).join('|')})(?=\\s*[:,;)]|\\s*$)`, 'g')
    out = out.replace(re, (m) => nameOf(m))
  }
  return out
}

/** `withCompanyNames` for a list of notes. */
export function notesWithNames(notes: string[] | null | undefined, symbols: Iterable<string>, nameOf: NameOf): string[] {
  const list = [...symbols]
  return (notes ?? []).map((n) => withCompanyNames(n, list, nameOf))
}
