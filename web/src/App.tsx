import { useEffect, useState } from 'react'
import { ClassifyError, getSession, signOut, UNREACHABLE } from './api'
import Classifier from './Classifier'
import './App.css'

type View =
  | { status: 'checking' }
  | { status: 'error'; message: string }
  | { status: 'signed-out'; message?: string }
  | { status: 'not-allowed'; email: string | null }
  | { status: 'ready'; email: string | null }

// Asks the API who's signed in. Never rejects, except when aborted.
async function loadView(signal: AbortSignal): Promise<View> {
  try {
    const session = await getSession(signal)
    if (!session) return { status: 'signed-out' }
    return session.allowed
      ? { status: 'ready', email: session.email }
      : { status: 'not-allowed', email: session.email }
  } catch (error) {
    if (signal.aborted) throw error
    return { status: 'error', message: error instanceof ClassifyError ? error.message : UNREACHABLE }
  }
}

export default function App() {
  const [view, setView] = useState<View>({ status: 'checking' })
  const [signOutError, setSignOutError] = useState<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    loadView(controller.signal).then(
      (next) => {
        if (!controller.signal.aborted) setView(next)
      },
      () => {}, // aborted on unmount
    )
    return () => controller.abort()
  }, [])

  const retry = async () => {
    setView({ status: 'checking' })
    setView(await loadView(new AbortController().signal))
  }

  const handleSignOut = async () => {
    setSignOutError(null)
    try {
      await signOut()
      setView({ status: 'signed-out' })
    } catch (error) {
      setSignOutError(error instanceof ClassifyError ? error.message : UNREACHABLE)
    }
  }

  const email = view.status === 'ready' || view.status === 'not-allowed' ? view.email : null

  return (
    <main>
      <header className="top">
        <div>
          <h1>Item Category Match</h1>
          <p className="intro">Find out what the item in a photo is and which thrift-store section it belongs in.</p>
        </div>
        {(view.status === 'ready' || view.status === 'not-allowed') && (
          <div className="account">
            {email && <span className="account-email">{email}</span>}
            <button type="button" className="link-button" onClick={handleSignOut}>
              Sign out
            </button>
          </div>
        )}
      </header>

      {signOutError && (
        <p className="error" role="alert">
          {signOutError}
        </p>
      )}

      {view.status === 'checking' && (
        <p className="loading" role="status">
          Checking your session…
        </p>
      )}

      {view.status === 'error' && (
        <div className="panel">
          <p className="error" role="alert">
            {view.message}
          </p>
          <button type="button" className="button" onClick={retry}>
            Try again
          </button>
        </div>
      )}

      {view.status === 'signed-out' && (
        <div className="panel">
          {view.message && <p className="notice">{view.message}</p>}
          <p>Sign in with an approved Google account to classify images.</p>
          {/* A full page load, because the sign-in goes through Google and back. */}
          <a className="button" href="/auth/login">
            Sign in with Google
          </a>
        </div>
      )}

      {view.status === 'not-allowed' && (
        <div className="panel">
          <p>
            {email ? `${email} isn't` : "This account isn't"} on the list of allowed users. Sign out and
            try another account, or ask to be added.
          </p>
        </div>
      )}

      {view.status === 'ready' && (
        <Classifier onSignedOut={(message) => setView({ status: 'signed-out', message })} />
      )}
    </main>
  )
}
