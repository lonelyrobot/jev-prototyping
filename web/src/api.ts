export interface KeyProbability {
  key: string
  label: string
  probability: number
}

// One level of the answer: the thrift-store section, or the item type within it.
export interface LevelResult {
  key: string
  label: string
  confidence: number
  probabilities: KeyProbability[] // sorted highest first by the API
}

export interface ClassifiedItem {
  section: LevelResult
  item: LevelResult // probabilities cover only the chosen section's items
}

// These duplicate the server's limits to avoid wasted requests. The server stays the authority:
// the formats are in CategoryApi/ImagePreparer.cs and the size limit is in CategoryApi/Program.cs.
export const ACCEPTED_TYPES = ['image/png', 'image/jpeg', 'image/webp', 'image/gif', 'image/bmp']
export const MAX_UPLOAD_BYTES = 20 * 1024 * 1024

export interface Session {
  email: string | null
  allowed: boolean
}

export const UNREACHABLE = "Couldn't reach the API. Is it running?"

export class ClassifyError extends Error {}

// The session cookie expired or was cleared, so the user has to sign in again.
export class SignedOutError extends ClassifyError {
  constructor() {
    super('Your session has ended. Sign in again.')
  }
}

// Returns null when signed out.
export async function getSession(signal: AbortSignal): Promise<Session | null> {
  let response: Response
  try {
    response = await fetch('/auth/me', { signal })
  } catch (error) {
    if (signal.aborted) throw error
    throw new ClassifyError(UNREACHABLE)
  }

  if (response.status === 401) return null
  if (!response.ok) throw new ClassifyError(UNREACHABLE)

  try {
    return (await response.json()) as Session
  } catch (error) {
    if (signal.aborted) throw error
    throw new ClassifyError(UNREACHABLE)
  }
}

export async function signOut(): Promise<void> {
  let response: Response
  try {
    response = await fetch('/auth/logout', { method: 'POST' })
  } catch {
    throw new ClassifyError(UNREACHABLE)
  }
  // 401 means the session had already ended.
  if (!response.ok && response.status !== 401) throw new ClassifyError(UNREACHABLE)
}

// Returns a message if the file shouldn't be uploaded.
export function validateFile(file: File): string | null {
  if (!ACCEPTED_TYPES.includes(file.type)) return 'Use a PNG, JPEG, WebP, GIF or BMP image.'
  if (file.size > MAX_UPLOAD_BYTES) return 'Image is over the 20 MiB limit.'
  return null
}

export async function classify(file: File, signal: AbortSignal): Promise<ClassifiedItem> {
  const form = new FormData()
  form.append('image', file)

  let response: Response
  try {
    response = await fetch('/category', { method: 'POST', body: form, signal })
  } catch (error) {
    if (signal.aborted) throw error
    throw new ClassifyError(UNREACHABLE)
  }

  if (response.status === 401) throw new SignedOutError()
  if (!response.ok) throw new ClassifyError(await errorMessage(response))

  try {
    return (await response.json()) as ClassifiedItem
  } catch (error) {
    if (signal.aborted) throw error
    throw new ClassifyError(UNREACHABLE)
  }
}

async function errorMessage(response: Response): Promise<string> {
  switch (response.status) {
    case 400:
      return (await readDetail(response)) ?? "That image couldn't be read."
    case 403:
      return "This account isn't allowed to use the classifier."
    case 413:
      return 'Image is over the 20 MiB limit.'
    case 502:
      // The API's own 502 has a problem body. A proxy also returns 502 when the API is down.
      return (await readDetail(response)) ? 'The classifier is unavailable. Try again.' : UNREACHABLE
    default:
      return UNREACHABLE
  }
}

// A failure from Kestrel or the proxy may not be JSON.
async function readDetail(response: Response): Promise<string | null> {
  try {
    const body: unknown = await response.json()
    const detail = (body as { detail?: unknown } | null)?.detail
    return typeof detail === 'string' && detail ? detail : null
  } catch {
    return null
  }
}
