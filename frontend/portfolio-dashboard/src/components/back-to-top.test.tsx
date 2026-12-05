import { act, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { BackToTop } from './back-to-top'

describe('BackToTop', () => {
  afterEach(() => { Object.defineProperty(window, 'scrollY', { value: 0, configurable: true }) })

  it('appears only after scrolling down and scrolls back to the top', () => {
    const scrollTo = vi.fn()
    window.scrollTo = scrollTo as unknown as typeof window.scrollTo
    window.matchMedia = vi.fn().mockReturnValue({ matches: false }) as unknown as typeof window.matchMedia
    render(<BackToTop />)
    const button = screen.getByLabelText('Back to top')
    expect(button).toHaveAttribute('aria-hidden', 'true')
    Object.defineProperty(window, 'scrollY', { value: 1200, configurable: true })
    act(() => { window.dispatchEvent(new Event('scroll')) })
    expect(button).toHaveAttribute('aria-hidden', 'false')
    fireEvent.click(button)
    expect(scrollTo).toHaveBeenCalledWith({ top: 0, behavior: 'smooth' })
  })
})
