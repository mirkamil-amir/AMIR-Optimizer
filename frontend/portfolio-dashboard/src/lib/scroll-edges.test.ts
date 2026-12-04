import { describe, expect, it } from 'vitest'
import { attachScrollEdges } from './scroll-edges'

/** A row whose sizes jsdom does not compute: set them by hand. */
function row(scrollWidth: number, clientWidth: number, scrollLeft = 0) {
  const el = document.createElement('nav')
  Object.defineProperty(el, 'scrollWidth', { configurable: true, value: scrollWidth })
  Object.defineProperty(el, 'clientWidth', { configurable: true, value: clientWidth })
  el.scrollLeft = scrollLeft
  return el
}

describe('scroll edges of a tab row (AMIR-68)', () => {
  it('marks only the side where tabs are hidden, and follows scrolling', () => {
    const el = row(600, 300)
    const detach = attachScrollEdges(el)
    expect(el.hasAttribute('data-more-right')).toBe(true)
    expect(el.hasAttribute('data-more-left')).toBe(false)
    el.scrollLeft = 150
    el.dispatchEvent(new Event('scroll'))
    expect(el.hasAttribute('data-more-left')).toBe(true)
    expect(el.hasAttribute('data-more-right')).toBe(true)
    el.scrollLeft = 300
    el.dispatchEvent(new Event('scroll'))
    expect(el.hasAttribute('data-more-right')).toBe(false)
    detach()
  })

  it('marks nothing when every tab fits', () => {
    const el = row(300, 300)
    attachScrollEdges(el)()
    expect(el.hasAttribute('data-more-left') || el.hasAttribute('data-more-right')).toBe(false)
  })
})
