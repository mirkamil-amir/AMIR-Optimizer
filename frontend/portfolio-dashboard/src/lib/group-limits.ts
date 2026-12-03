/**
 * Ranges per sector, market, currency or label in Math Optimization (AMIR-66) – the room check of one kind of limit, the
 * same rule as the server's pre-check (`MeanVarianceOptimizer.GroupRoomProblem`), and "Make it fit".
 *
 * All numbers are whole percentages as in the form. A group is "limited" when its minimum is above 0 or its maximum
 * below 100. Within one kind every stock is in at most one group, so the kind fits exactly when
 *   Σ over limited groups max(minimum, n·min weight) + (other stocks)·min weight ≤ invested ≤
 *   Σ over limited groups min(maximum, n·max weight) + (other stocks)·max weight,
 * and no group's minimum is above what it can hold. Conflicts between kinds are left to the server, which names them.
 */

/** A group of one kind with its stocks in the universe and the range chosen for it (undefined = open end). */
export interface RangeGroup {
  key: string
  name: string
  /** Stocks of the universe in the group. */
  stocks: number
  min?: number
  max?: number
}

/** Weights that apply to every stock (percent): min/max weight per asset and the share to invest (100 − cash reserve). */
export interface WeightRules {
  minWeight: number
  maxWeight: number
  invested: number
}

export interface Room {
  /** Smallest and largest share the kind's groups and the other stocks can take together. */
  low: number
  high: number
  invested: number
  /** Points missing (high below invested) or too many (low above invested); 0 when it fits. */
  shortfall: number
  excess: number
  /** A group whose minimum it cannot hold, if any. */
  overfull: { name: string; min: number; holds: number } | null
  fits: boolean
  /** Some group has a minimum or a maximum. */
  limited: boolean
}

const isLimited = (g: RangeGroup) => (g.min ?? 0) > 0 || (g.max ?? 100) < 100
/** What a group can hold: its maximum or, if smaller, its stocks at the maximum weight per asset. */
export const groupHolds = (g: RangeGroup, rules: WeightRules) => Math.min(g.max ?? 100, Math.min(100, g.stocks * rules.maxWeight))

/** The room of one kind of limit. `otherStocks` = stocks of the universe in no limited group of this kind. */
export function roomOf(groups: RangeGroup[], otherStocks: number, rules: WeightRules): Room {
  const limited = groups.filter(isLimited)
  const free = otherStocks + groups.filter((g) => !isLimited(g)).reduce((n, g) => n + g.stocks, 0)
  const freeHigh = Math.min(100, free * rules.maxWeight)
  const freeLow = free * rules.minWeight
  const high = limited.reduce((s, g) => s + groupHolds(g, rules), 0) + freeHigh
  const low = limited.reduce((s, g) => s + Math.max(g.min ?? 0, g.stocks * rules.minWeight), 0) + freeLow
  const over = limited.find((g) => (g.min ?? 0) > groupHolds(g, rules) + 1e-9)
  const shortfall = Math.max(0, round(rules.invested - high))
  const excess = Math.max(0, round(low - rules.invested))
  return {
    low: round(low), high: round(high), invested: rules.invested, shortfall, excess,
    overfull: over ? { name: over.name, min: over.min!, holds: round(groupHolds(over, rules)) } : null,
    fits: shortfall === 0 && excess === 0 && !over, limited: limited.length > 0,
  }
}

/** One sentence on the room, for the summary line under a kind's ranges. */
export function describeRoom(r: Room, noun: string): string {
  if (r.overfull) return `${r.overfull.name} needs at least ${r.overfull.min} % but can hold at most ${r.overfull.holds} %.`
  if (r.shortfall > 0) return `The ${noun} can hold at most ${r.high} % of the ${r.invested} % to invest – ${r.shortfall} points short.`
  if (r.excess > 0) return `The ${noun}' minimums add up to ${r.low} %, ${r.excess} points above the ${r.invested} % to invest.`
  if (!r.limited) return 'No limits.'
  return `Fits: the ${noun} hold between ${r.low} % and ${Math.min(r.high, 100)} % of the ${r.invested} % to invest.`
}

/**
 * Changes the ranges as little as possible – the same amount for every limited group – so the kind fits: minimums a group
 * cannot hold come down to what it holds; maximums below 100 rise by the same whole points until the room reaches the
 * invested share; minimums above 0 fall by the same points until they fit. Returns the groups unchanged when nothing helps
 * (the maximum weight per asset is then the limit) or nothing is needed.
 */
export function makeItFit(groups: RangeGroup[], otherStocks: number, rules: WeightRules): RangeGroup[] {
  let next = groups.map((g) => {
    const holds = Math.min(100, g.stocks * rules.maxWeight)
    return (g.min ?? 0) > Math.min(g.max ?? 100, holds) ? { ...g, min: Math.floor(Math.min(g.max ?? 100, holds)) } : g
  })
  if (roomOf(next, otherStocks, rules).shortfall > 0) {
    for (let step = 1; step <= 100; step++) {
      const raised = next.map((g) => (g.max !== undefined && g.max < 100 ? { ...g, max: Math.min(100, g.max + step) } : g))
      if (roomOf(raised, otherStocks, rules).shortfall === 0) { next = raised; break }
      if (step === 100) return groups
    }
  }
  if (roomOf(next, otherStocks, rules).excess > 0) {
    for (let step = 1; step <= 100; step++) {
      const lowered = next.map((g) => (g.min !== undefined && g.min > 0 ? { ...g, min: Math.max(0, g.min - step) } : g))
      if (roomOf(lowered, otherStocks, rules).excess === 0) { next = lowered; break }
      if (step === 100) return groups
    }
  }
  return next
}

const round = (v: number) => Math.round(v * 100) / 100
