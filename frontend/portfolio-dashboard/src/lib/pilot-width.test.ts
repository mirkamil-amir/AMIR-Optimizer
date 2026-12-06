import { describe, expect, it } from 'vitest'
import { clampPilotWidth, PILOT_WIDTH_DEFAULT, PILOT_WIDTH_MIN, pilotWidthMax } from './pilot-width'

describe('Pilot panel width', () => {
  it('stays between a readable minimum and room for the page', () => {
    expect(clampPilotWidth(100, 1600)).toBe(PILOT_WIDTH_MIN)
    expect(clampPilotWidth(700.4, 1600)).toBe(700)
    expect(clampPilotWidth(1400, 1600)).toBe(1000) // never wider than 1000 px
    expect(clampPilotWidth(900, 1000)).toBe(680) // keeps 320 px of the page
  })

  it('falls back to the default and never goes under the minimum on small screens', () => {
    expect(clampPilotWidth(Number.NaN, 1600)).toBe(PILOT_WIDTH_DEFAULT)
    expect(pilotWidthMax(500)).toBe(PILOT_WIDTH_MIN)
  })
})
