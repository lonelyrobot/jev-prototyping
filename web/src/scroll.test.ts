import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { scrollIntoViewSlowly } from './scroll'

// An element whose top is `top` px below the top of the window.
const elementAt = (top: number, height = 200) =>
  ({ getBoundingClientRect: () => ({ top, bottom: top + height }) }) as Element

let frames: FrameRequestCallback[]
const scrollTo = vi.fn()

// Runs the next animation frame at the given time.
const frameAt = (time: number) => frames.shift()?.(time)

beforeEach(() => {
  frames = []
  scrollTo.mockReset()
  vi.stubGlobal('scrollTo', scrollTo)
  vi.stubGlobal('scrollY', 100)
  vi.stubGlobal('innerHeight', 800)
  vi.stubGlobal('requestAnimationFrame', (callback: FrameRequestCallback) => frames.push(callback))
  vi.stubGlobal('cancelAnimationFrame', () => (frames = []))
  vi.stubGlobal('matchMedia', () => ({ matches: false }))
})

afterEach(() => vi.unstubAllGlobals())

const tops = () => scrollTo.mock.calls.map(([options]) => (options as ScrollToOptions).top)

describe('scrollIntoViewSlowly', () => {
  it('scrolls gradually over the duration and ends with the element near the top', () => {
    scrollIntoViewSlowly(elementAt(1000), 900)

    frameAt(0)
    frameAt(300)
    frameAt(600)
    frameAt(900)

    // From 100 to 100 + 1000 - 16: starting slowly, ending exactly there.
    expect(tops()[0]).toBe(100)
    expect(tops()[1]).toBeGreaterThan(100)
    expect(tops()[1]).toBeLessThan(600)
    expect(tops().at(-1)).toBe(1084)
    expect(frames).toHaveLength(0)
  })

  it('does nothing when the element is already fully visible', () => {
    scrollIntoViewSlowly(elementAt(300))

    expect(frames).toHaveLength(0)
    expect(scrollTo).not.toHaveBeenCalled()
  })

  it('jumps straight there when the user prefers reduced motion', () => {
    vi.stubGlobal('matchMedia', () => ({ matches: true }))

    scrollIntoViewSlowly(elementAt(1000))

    expect(tops()).toEqual([1084])
    expect(frames).toHaveLength(0)
  })

  it('stops when the user scrolls', () => {
    scrollIntoViewSlowly(elementAt(1000), 900)
    frameAt(0)

    window.dispatchEvent(new Event('wheel'))

    expect(frames).toHaveLength(0)
    expect(tops()).toHaveLength(1)
  })
})
