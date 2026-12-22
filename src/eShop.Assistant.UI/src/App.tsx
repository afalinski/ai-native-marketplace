import type { User, UserManager } from 'oidc-client-ts'
import { useCallback, useEffect, useState } from 'react'
import { callbackPath, createUserManager } from './auth'
import { Banner } from './components/Banner'
import { Chat } from './components/Chat'
import { LoginScreen } from './components/LoginScreen'

const identityUrl = import.meta.env.VITE_IDENTITY_URL
const assistantUrl = import.meta.env.VITE_ASSISTANT_URL
const userManager: UserManager | null = identityUrl && assistantUrl ? createUserManager(identityUrl) : null

// The authorization code works once, and StrictMode runs effects twice.
let callback: Promise<User> | undefined

function App() {
  const [user, setUser] = useState<User | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [signingIn, setSigningIn] = useState(() => window.location.pathname === callbackPath)

  useEffect(() => {
    if (!userManager || (window.location.pathname !== callbackPath && !callback)) return

    callback ??= userManager.signinRedirectCallback()
    callback
      .then(setUser, () => setError('Login failed. Please try again.'))
      .finally(() => {
        window.history.replaceState(null, '', '/')
        setSigningIn(false)
      })
  }, [])

  const sessionExpired = useCallback(() => {
    setUser(null)
    setError('Please log in again.')
  }, [])

  if (!userManager) {
    return (
      <Banner
        banner={{
          kind: 'error',
          text: 'Configuration error: set VITE_IDENTITY_URL and VITE_ASSISTANT_URL.',
        }}
      />
    )
  }

  const unreachable = () => setError('Could not reach the identity service.')

  return (
    <>
      {error && (
        <div className="app-toast">
          <Banner banner={{ kind: 'error', text: error }} onDismiss={() => setError(null)} />
        </div>
      )}
      {user ? (
        <Chat
          token={user.access_token}
          onUnauthorized={sessionExpired}
          onSignOut={() => void userManager.signoutRedirect().catch(unreachable)}
        />
      ) : (
        <LoginScreen signingIn={signingIn} onSignIn={() => void userManager.signinRedirect().catch(unreachable)} />
      )}
    </>
  )
}

export default App
