import { describe, expect, it } from 'vitest'
import { wordCase } from './format'

describe('wordCase', () => {
  it('capitalizes the first letter of every word and keeps the rest as typed', () => {
    expect(wordCase('global test portfolio')).toBe('Global Test Portfolio')
    expect(wordCase('Testing the multy portfolio feature')).toBe('Testing The Multy Portfolio Feature')
    expect(wordCase('my EUR fund (long term)')).toBe('My EUR Fund (Long Term)')
    expect(wordCase('multi-currency test')).toBe('Multi-currency Test')
  })
  it('leaves empty values alone', () => {
    expect(wordCase(null)).toBeNull()
    expect(wordCase('')).toBe('')
  })
})
