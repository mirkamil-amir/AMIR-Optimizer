import type { StockListItem } from './types'

/**
 * Stocks, ETFs and indexes share one page (`/stocks/:symbol`) and the watchlist (AMIR-71); this names the kind and what an
 * ETF or index tracks, so neither is presented as a company. Indexes are not investable: never selectable for a portfolio.
 */
export type InstrumentKind = StockListItem['assetType']

const NAMES: Record<InstrumentKind, string> = { Equity: 'Stock', Etf: 'ETF', Index: 'Index' }

export function kindName(type: InstrumentKind) {
  return NAMES[type]
}

/** Only stocks have company accounts, analyst data, company descriptions and stock labels. */
export function isCompany(type: InstrumentKind) {
  return type === 'Equity'
}

/** Stocks and ETFs can be held; an index is a measure of a market, not something to buy. */
export function isInvestable(type: InstrumentKind) {
  return type !== 'Index'
}

/** "ETF · S&P 500 Communication Services sector", "Index · DAX – …", or null for stocks (they show sector and indices). */
export function kindAndTracks(s: Pick<StockListItem, 'assetType' | 'tracks'>) {
  if (isCompany(s.assetType)) return null
  return s.tracks ? `${kindName(s.assetType)} · ${s.tracks}` : kindName(s.assetType)
}
