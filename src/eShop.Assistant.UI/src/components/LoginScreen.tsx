import { LogoIcon } from './icons'
import './login.css'

interface Props {
  signingIn: boolean
  onSignIn: () => void
}

export function LoginScreen({ signingIn, onSignIn }: Props) {
  return (
    <main className="login">
      <div className="login-card">
        <LogoIcon />
        <h1>AI-native Marketplace</h1>
        <p>Ask about orders, buyers and the catalog. Every change waits for your confirmation.</p>
        {signingIn ? (
          <p className="login-progress" role="status">
            Signing in…
          </p>
        ) : (
          <button type="button" className="button button-primary" onClick={onSignIn}>
            Sign in with eShop Identity
          </button>
        )}
        <p className="login-note">Demo users: support, alice</p>
      </div>
    </main>
  )
}
