// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import page from '../index.html?raw'

// App reads the environment when it is loaded.
const loadApp = async (identityUrl: string, assistantUrl: string) => {
  vi.resetModules()
  vi.stubEnv('VITE_IDENTITY_URL', identityUrl)
  vi.stubEnv('VITE_ASSISTANT_URL', assistantUrl)
  return (await import('./App')).default
}

describe('App', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllEnvs()
  })

  it('shows a configuration error when a variable is missing', async () => {
    const App = await loadApp('https://identity.test', '')

    render(<App />)

    expect(screen.getByRole('alert').textContent).toContain('Configuration error')
  })

  it('names the browser tab after the brand', () => {
    expect(page).toContain('<title>AI-native Marketplace</title>')
  })

  it('offers the login', async () => {
    const App = await loadApp('https://identity.test', 'https://assistant.test')

    render(<App />)

    expect(screen.getByRole('button', { name: 'Sign in with eShop Identity' })).toBeTruthy()
    expect(screen.getByRole('heading', { name: 'AI-native Marketplace' })).toBeTruthy()
  })
})
