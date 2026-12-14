const MARGIN = 16 // px left above the element

// Starts slowly, speeds up, then settles.
const easeInOut = (t: number) => (t < 0.5 ? 4 * t * t * t : 1 - (-2 * t + 2) ** 3 / 2)

// 'instant', so a CSS scroll-behavior: smooth can't animate each step on top of this.
const scrollTo = (top: number) => window.scrollTo({ top, behavior: 'instant' })

// Scrolls the page until the element's top is near the top of the window, over `duration` ms.
// The browser's own smooth scrolling can't be slowed down, so this animates it frame by frame.
// It does nothing if the element is already fully visible, jumps instead if the user prefers
// reduced motion, and stops as soon as the user scrolls, touches or presses a key.
// Returns a function that stops it.
export function scrollIntoViewSlowly(element: Element, duration = 900): () => void {
  const rect = element.getBoundingClientRect()
  if (rect.top >= 0 && rect.bottom <= window.innerHeight) return () => {}

  const start = window.scrollY
  const distance = rect.top - MARGIN

  if (window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) {
    scrollTo(start + distance)
    return () => {}
  }

  const events = ['wheel', 'touchstart', 'keydown'] as const
  let frame = 0
  let startTime: number | null = null

  const stop = () => {
    cancelAnimationFrame(frame)
    events.forEach((name) => window.removeEventListener(name, stop))
  }

  const step = (now: number) => {
    startTime ??= now
    const progress = Math.min(1, (now - startTime) / duration)
    scrollTo(start + distance * easeInOut(progress))
    if (progress < 1) frame = requestAnimationFrame(step)
    else stop()
  }

  events.forEach((name) => window.addEventListener(name, stop, { passive: true }))
  frame = requestAnimationFrame(step)
  return stop
}
