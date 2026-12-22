import { InMemoryWebStorage, UserManager, WebStorageStateStore } from 'oidc-client-ts'

export const callbackPath = '/auth/callback'

export function createUserManager(authority: string): UserManager {
  const origin = window.location.origin

  return new UserManager({
    authority,
    client_id: 'eshop-assistant-ui',
    response_type: 'code',
    scope: 'openid profile assistant',
    redirect_uri: `${origin}${callbackPath}`,
    post_logout_redirect_uri: `${origin}/`,
    // Tokens live in memory only: a reload means logging in again.
    userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
    // The state and the PKCE verifier (no tokens) must survive the redirect to Identity and back.
    stateStore: new WebStorageStateStore({ store: window.sessionStorage }),
    // There is no refresh token; an expired token ends in a 401 and a new login.
    automaticSilentRenew: false,
  })
}
