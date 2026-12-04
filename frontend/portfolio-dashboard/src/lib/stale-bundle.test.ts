import { describe, expect, it } from 'vitest'
import { shouldReloadForStaleBundle } from './stale-bundle'

describe('stale bundle reload', () => {
  it('reloads once, not again within a minute', () => {
    expect(shouldReloadForStaleBundle(1_000_000, null)).toBe(true)
    expect(shouldReloadForStaleBundle(1_000_000, String(1_000_000 - 30_000))).toBe(false)
    expect(shouldReloadForStaleBundle(1_000_000, String(1_000_000 - 61_000))).toBe(true)
  })
})
