import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { MAX_UPLOAD_BYTES, type ClassifiedItem } from './api'

const png = (name = 'a.png') => new File(['x'], name, { type: 'image/png' })

// A result whose item is shown as the heading.
const result = (item: string, section = 'kitchen', sectionLabel = 'Kitchen and housewares'): ClassifiedItem => ({
  section: {
    key: section,
    label: sectionLabel,
    confidence: 0.9,
    probabilities: [
      { key: section, label: sectionLabel, probability: 0.9 },
      { key: 'decor', label: 'Home decor', probability: 0.1 },
    ],
  },
  item: {
    key: item.toLowerCase(),
    label: item,
    confidence: 0.6,
    probabilities: [
      { key: item.toLowerCase(), label: item, probability: 0.6 },
      { key: 'other', label: 'Other', probability: 0.4 },
    ],
  },
})

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

// fetch is routed by URL, so each test mocks only the endpoint it's about.
const classifyMock = vi.fn<typeof fetch>()
const sessionMock = vi.fn<() => Promise<Response>>()
const logoutMock = vi.fn<() => Promise<Response>>()

const fetchMock = vi.fn<typeof fetch>((input, init) => {
  if (input === '/auth/me') return sessionMock()
  if (input === '/auth/logout') return logoutMock()
  return classifyMock(input, init)
})

const ME = 'me@example.com'

// The bar labels in the results list with this accessible name, in order.
const barLabels = (name: string) =>
  within(screen.getByRole('list', { name }))
    .getAllByRole('listitem')
    .map((bar) => bar.querySelector('.bar-label')?.textContent)

function drop(...files: File[]) {
  fireEvent.drop(screen.getByLabelText(/drop an image/i), { dataTransfer: { files } })
}

// Renders and waits for the session check to show the drop zone.
async function renderSignedIn() {
  render(<App />)
  await screen.findByLabelText(/drop an image/i)
}

beforeEach(() => {
  classifyMock.mockReset()
  sessionMock.mockReset()
  sessionMock.mockImplementation(async () => json({ email: ME, allowed: true }))
  logoutMock.mockReset()
  logoutMock.mockImplementation(async () => new Response(null, { status: 204 }))
  fetchMock.mockClear()
  vi.stubGlobal('fetch', fetchMock)
  // jsdom doesn't implement these.
  let previews = 0
  URL.createObjectURL = vi.fn(() => `blob:preview-${++previews}`)
  URL.revokeObjectURL = vi.fn()
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('uploading', () => {
  it('sends the file in the image field and shows the item, its section and both sets of bars', async () => {
    classifyMock.mockResolvedValue(json(result('Pots and pans')))
    await renderSignedIn()
    const file = png()

    drop(file)

    expect(await screen.findByRole('heading', { name: 'Pots and pans' })).toBeTruthy()
    const results = screen.getByRole('region', { name: 'Results' })
    expect(results.querySelector('.section-name')?.textContent).toBe('Kitchen and housewares')
    expect(within(results).getByText('60% item, 90% section confidence')).toBeTruthy()
    expect(barLabels('Item types in Kitchen and housewares')).toEqual(['Pots and pans', 'Other'])
    expect(barLabels('Sections')).toEqual(['Kitchen and housewares', 'Home decor'])
    expect(within(results).getByText('🍳')).toBeTruthy()

    const [url, init] = classifyMock.mock.calls[0]
    expect(url).toBe('/category')
    expect(init?.method).toBe('POST')
    expect((init!.body as FormData).get('image')).toEqual(file)
  })

  it('works through the file input as well', async () => {
    classifyMock.mockResolvedValue(json(result('Headphones')))
    await renderSignedIn()

    fireEvent.change(screen.getByLabelText(/drop an image/i), { target: { files: [png()] } })

    expect(await screen.findByRole('heading', { name: 'Headphones' })).toBeTruthy()
  })

  it('uploads only the first of several files and says so', async () => {
    classifyMock.mockResolvedValue(json(result('Mugs')))
    await renderSignedIn()
    const first = png('first.png')

    drop(first, png('second.png'))

    await screen.findByRole('heading', { name: 'Mugs' })
    expect(classifyMock).toHaveBeenCalledTimes(1)
    expect((classifyMock.mock.calls[0][1]!.body as FormData).get('image')).toEqual(first)
    expect(screen.getByText('Only the first of 2 files was used.')).toBeTruthy()
  })

  it('gives an unknown section a neutral icon', async () => {
    classifyMock.mockResolvedValue(json(result('Kites', 'outdoor', 'Outdoor')))
    await renderSignedIn()

    drop(png())

    expect(await screen.findByRole('heading', { name: 'Kites' })).toBeTruthy()
    expect(within(screen.getByRole('region', { name: 'Results' })).getByText('📦')).toBeTruthy()
  })

  it('aborts the first request when a second image is dropped', async () => {
    let firstSignal: AbortSignal | undefined
    classifyMock.mockImplementationOnce(
      (_url, init) =>
        new Promise((_resolve, reject) => {
          firstSignal = init?.signal ?? undefined
          firstSignal?.addEventListener('abort', () =>
            reject(new DOMException('Aborted', 'AbortError')),
          )
        }),
    )
    classifyMock.mockResolvedValueOnce(json(result('Headphones')))
    await renderSignedIn()

    drop(png('slow.png'))
    drop(png('fast.png'))

    expect(await screen.findByRole('heading', { name: 'Headphones' })).toBeTruthy()
    expect(firstSignal?.aborted).toBe(true)
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('revokes the previous preview when the image is replaced', async () => {
    classifyMock.mockImplementation(async () => json(result('Mugs')))
    await renderSignedIn()

    drop(png())
    await screen.findByRole('heading', { name: 'Mugs' })
    expect(URL.revokeObjectURL).not.toHaveBeenCalled()

    drop(png())
    await waitFor(() => expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:preview-1'))
  })
})

describe('checks before uploading', () => {
  it('rejects an unsupported type without calling the API', async () => {
    await renderSignedIn()

    drop(new File(['<svg/>'], 'a.svg', { type: 'image/svg+xml' }))

    expect((await screen.findByRole('alert')).textContent).toMatch(/PNG, JPEG, WebP, GIF or BMP/)
    expect(classifyMock).not.toHaveBeenCalled()
  })

  it('rejects a file over 20 MiB without calling the API', async () => {
    await renderSignedIn()
    const big = png()
    Object.defineProperty(big, 'size', { value: MAX_UPLOAD_BYTES + 1 })

    drop(big)

    expect((await screen.findByRole('alert')).textContent).toBe('Image is over the 20 MiB limit.')
    expect(classifyMock).not.toHaveBeenCalled()
  })
})

describe('API errors', () => {
  const unreachable = "Couldn't reach the API. Is it running?"

  it.each<[string, () => Response, string]>([
    ['400 with detail', () => json({ detail: 'Aspect ratio too extreme.' }, 400), 'Aspect ratio too extreme.'],
    ['400 without detail', () => json({}, 400), "That image couldn't be read."],
    ['400 with a non-JSON body', () => new Response('nope', { status: 400 }), "That image couldn't be read."],
    ['403', () => new Response('', { status: 403 }), "This account isn't allowed to use the classifier."],
    ['413', () => new Response('', { status: 413 }), 'Image is over the 20 MiB limit.'],
    ['502', () => json({ detail: 'Upstream model error.' }, 502), 'The classifier is unavailable. Try again.'],
    ['a 502 from a proxy with the API down', () => new Response('', { status: 502 }), unreachable],
    ['another status', () => new Response('', { status: 500 }), unreachable],
    ['a non-JSON 200', () => new Response('<html>', { status: 200 }), unreachable],
  ])('shows the mapped message for %s', async (_name, response, message) => {
    classifyMock.mockResolvedValue(response())
    await renderSignedIn()

    drop(png())

    expect((await screen.findByRole('alert')).textContent).toBe(message)
  })

  it('shows the mapped message for a network failure', async () => {
    classifyMock.mockRejectedValue(new TypeError('Failed to fetch'))
    await renderSignedIn()

    drop(png())

    expect((await screen.findByRole('alert')).textContent).toBe(unreachable)
  })
})

const signInLink = () => screen.findByRole('link', { name: 'Sign in with Google' })

describe('session', () => {
  it('shows the sign-in link when signed out, and no drop zone', async () => {
    sessionMock.mockImplementation(async () => new Response('', { status: 401 }))
    render(<App />)

    expect((await signInLink()).getAttribute('href')).toBe('/auth/login')
    expect(screen.queryByLabelText(/drop an image/i)).toBeNull()
    expect(screen.queryByRole('button', { name: 'Sign out' })).toBeNull()
  })

  it('tells an unlisted account it isn’t allowed, and offers sign-out', async () => {
    sessionMock.mockImplementation(async () => json({ email: 'stranger@example.com', allowed: false }))
    render(<App />)

    expect(await screen.findByText(/stranger@example.com isn't on the list of allowed users/)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeTruthy()
    expect(screen.queryByLabelText(/drop an image/i)).toBeNull()
  })

  it('shows the signed-in email with the drop zone', async () => {
    await renderSignedIn()

    expect(screen.getByText(ME)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeTruthy()
  })

  it('signs out and returns to the sign-in view', async () => {
    await renderSignedIn()

    fireEvent.click(screen.getByRole('button', { name: 'Sign out' }))

    await signInLink()
    expect(logoutMock).toHaveBeenCalledTimes(1)
    expect(fetchMock).toHaveBeenCalledWith('/auth/logout', { method: 'POST' })
    expect(screen.queryByText(ME)).toBeNull()
  })

  it('stays signed in and says so if sign-out fails', async () => {
    logoutMock.mockRejectedValue(new TypeError('Failed to fetch'))
    await renderSignedIn()

    fireEvent.click(screen.getByRole('button', { name: 'Sign out' }))

    expect((await screen.findByRole('alert')).textContent).toBe("Couldn't reach the API. Is it running?")
    expect(screen.getByLabelText(/drop an image/i)).toBeTruthy()
  })

  it('returns to sign-in with a message when the session ends during an upload', async () => {
    classifyMock.mockResolvedValue(new Response('', { status: 401 }))
    await renderSignedIn()

    drop(png())

    await signInLink()
    expect(screen.getByText('Your session has ended. Sign in again.')).toBeTruthy()
    expect(screen.queryByLabelText(/drop an image/i)).toBeNull()
  })

  it('shows an error with a retry when the session check fails', async () => {
    sessionMock.mockRejectedValueOnce(new TypeError('Failed to fetch'))
    render(<App />)

    expect((await screen.findByRole('alert')).textContent).toBe("Couldn't reach the API. Is it running?")

    fireEvent.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await screen.findByLabelText(/drop an image/i)).toBeTruthy()
    expect(sessionMock).toHaveBeenCalledTimes(2)
  })
})
