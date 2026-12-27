import { describe, expect, it } from 'vitest'
import {
  cameraFor, cameraForCountries, densestMarkets, dotSpacing, frameFor, isPhone, MAP_HEIGHT, MAP_WIDTH, MAX_ZOOM, MIN_DOT_PX, project, sameCamera,
  targetCountries, toMapBox, transitionMs, WORLD,
} from './map-camera'
import { venueByCountry } from './markets'

const W = 1200
const H = 600

/** Pixel box of the framed region under the camera, to check it is fully visible. */
function visible(countries: string[]) {
  const box = frameFor(countries)!
  const camera = cameraFor(box, W, H)
  const [x0, y0] = project(box.x0 - 180, 84 - box.y0, camera, W, H)
  const [x1, y1] = project(box.x1 - 180, 84 - box.y1, camera, W, H)
  return { camera, x0, y0, x1, y1 }
}

describe('map camera', () => {
  it('frames one market by its region: a German listing brings Europe into view', () => {
    const de = frameFor(['DE'])!
    expect(de).toEqual(toMapBox(venueByCountry.get('DE')!.frame))
    const { camera, x0, x1, y0, y1 } = visible(['DE'])
    expect(camera.k).toBeGreaterThan(2)
    for (const [x, y] of [[x0, y0], [x1, y1]]) {
      expect(x).toBeGreaterThanOrEqual(0); expect(x).toBeLessThanOrEqual(W)
      expect(y).toBeGreaterThanOrEqual(0); expect(y).toBeLessThanOrEqual(H)
    }
    // Frankfurt is near the middle of the view.
    const [fx] = project(8.68, 50.11, camera, W, H)
    expect(Math.abs(fx - W / 2)).toBeLessThan(W * 0.15)
  })

  it('frames several stocks of one country like one (duplicates do not change the frame)', () => {
    expect(frameFor(['US', 'US', 'US'])).toEqual(frameFor(['US']))
    expect(cameraFor(frameFor(['JP', 'JP']), W, H)).toEqual(cameraFor(frameFor(['JP']), W, H))
  })

  it('frames several countries of one region together (Germany, France, UK = Europe)', () => {
    expect(frameFor(['DE', 'FR', 'GB'])).toEqual(frameFor(['DE']))
  })

  it('zooms out for markets on several continents, keeping all of them in view', () => {
    const europe = cameraFor(frameFor(['DE']), W, H)
    const global = visible(['US', 'DE', 'JP'])
    expect(global.camera.k).toBeLessThan(europe.k)
    expect(global.x0).toBeGreaterThanOrEqual(0)
    expect(global.x1).toBeLessThanOrEqual(W)
    for (const c of ['US', 'DE', 'JP']) {
      const v = venueByCountry.get(c)!
      const [x, y] = project(v.lon, v.lat, global.camera, W, H)
      expect(x).toBeGreaterThan(0); expect(x).toBeLessThan(W)
      expect(y).toBeGreaterThan(0); expect(y).toBeLessThan(H)
    }
  })

  it('shows the world for no markets or unknown ones, and never zooms beyond the limits', () => {
    expect(frameFor([])).toBeNull()
    expect(frameFor(['XX', 'ZZ'])).toBeNull()
    expect(frameFor(['XX', 'JP'])).toEqual(frameFor(['JP']))
    expect(cameraFor(null, W, H)).toEqual(WORLD)
    expect(cameraFor(frameFor(['DE']), 0, 0)).toEqual(WORLD)
    for (const c of venueByCountry.keys()) {
      const k = cameraFor(frameFor([c]), W, H).k
      expect(k).toBeGreaterThanOrEqual(1)
      expect(k).toBeLessThanOrEqual(MAX_ZOOM)
    }
    expect(cameraFor(frameFor([...venueByCountry.keys()]), W, H).k).toBeLessThan(1.6)
  })

  it('adapts to the viewport: a narrow phone screen still contains the framed region', () => {
    for (const [w, h] of [[390, 700], [820, 1000], [1600, 700]]) {
      const box = frameFor(['GB'])!
      const camera = cameraFor(box, w, h)
      const [x0] = project(box.x0 - 180, 0, camera, w, h)
      const [x1] = project(box.x1 - 180, 0, camera, w, h)
      expect(x0).toBeGreaterThanOrEqual(-1)
      expect(x1).toBeLessThanOrEqual(w + 1)
    }
  })

  describe('on phones', () => {
    const phones: [number, number][] = [[320, 472], [375, 716], [390, 748], [430, 836]]
    const all = [...venueByCountry.keys()]
    const at = (country: string, countries: string[], w: number, h: number, focus: string | null = null) => {
      const v = venueByCountry.get(country)!
      return project(v.lon, v.lat, cameraForCountries(countries, w, h, focus), w, h)
    }

    it('fills the whole screen with map for every selection', () => {
      for (const [w, h] of phones) {
        for (const countries of [[], all, ['US', 'JP'], ...all.map((c) => [c])]) {
          const camera = cameraForCountries(countries, w, h)
          const [x0, y0] = project(-180, 84, camera, w, h)
          const [x1, y1] = project(MAP_WIDTH - 180, 84 - MAP_HEIGHT, camera, w, h)
          expect(Math.max(x0, y0)).toBeLessThanOrEqual(1)
          expect(x1).toBeGreaterThanOrEqual(w - 1)
          expect(y1).toBeGreaterThanOrEqual(h - 1)
        }
      }
    })

    it('shows the city of every single market, and Europe without one', () => {
      for (const [w, h] of phones) {
        for (const c of all) {
          const [x, y] = at(c, [c], w, h)
          expect(x, c).toBeGreaterThan(0); expect(x, c).toBeLessThan(w)
          expect(y, c).toBeGreaterThan(0); expect(y, c).toBeLessThan(h)
        }
        expect(cameraForCountries([], w, h)).toEqual(cameraForCountries(['DE'], w, h))
      }
    })

    it('markets too far apart: the part of the world with most of them, or with the focused one', () => {
      const [w, h] = [375, 716]
      const mixed = ['US', 'DE', 'FR', 'JP']
      expect(at('DE', mixed, w, h)[0]).toBeGreaterThan(0)
      expect(at('DE', mixed, w, h)[0]).toBeLessThan(w)
      expect(at('JP', mixed, w, h)[0]).toBeGreaterThan(w)
      expect(at('JP', mixed, w, h, 'JP')[0]).toBeLessThan(w)
      expect(densestMarkets(['US', 'JP'], 60)).toEqual(['US'])
      expect(densestMarkets(mixed, 60)).toEqual(['DE', 'FR'])
    })

    it('applies to upright narrow screens only and keeps land dots apart', () => {
      expect(isPhone(375, 716)).toBe(true)
      expect(isPhone(812, 300)).toBe(false)
      expect(isPhone(820, 1000)).toBe(false)
      expect(isPhone(0, 0)).toBe(false)
      expect(dotSpacing(0.9, 375, 716) * (375 / MAP_WIDTH)).toBeCloseTo(MIN_DOT_PX, 2)
      expect(dotSpacing(0.9, W, H)).toBe(0.9)
      expect(cameraForCountries(['DE'], W, H)).toEqual(cameraFor(frameFor(['DE']), W, H))
    })
  })

  it('times moves by distance: local adjustments are quick, intercontinental moves calm, within 450–1400 ms', () => {
    const europe = cameraFor(frameFor(['DE']), W, H)
    const europePlus = cameraFor(frameFor(['DE', 'IT']), W, H)
    const japan = cameraFor(frameFor(['JP']), W, H)
    expect(transitionMs(europe, europePlus, W, H)).toBe(450)
    const far = transitionMs(europe, japan, W, H)
    expect(far).toBeGreaterThan(900)
    expect(far).toBeLessThanOrEqual(1400)
    expect(transitionMs(WORLD, europe, W, H)).toBeGreaterThan(450)
    expect(sameCamera(europe, { ...europe, tx: europe.tx + 0.1 })).toBe(true)
  })

  it('chooses the target from the viewing mode', () => {
    expect(targetCountries('auto', ['US', 'DE'], null)).toEqual(['US', 'DE'])
    expect(targetCountries('auto', ['US'], 'JP')).toEqual(['US', 'JP'])
    expect(targetCountries('auto', ['US', 'JP'], 'JP')).toEqual(['US', 'JP'])
    expect(targetCountries('world', ['US', 'DE'], 'DE')).toEqual([])
    expect(targetCountries('IN', ['US', 'DE'], null)).toEqual(['IN'])
  })
})
