// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import { Markdown } from './Markdown'

const html = (text: string) => render(<Markdown text={text} />).container

describe('Markdown', () => {
  afterEach(cleanup)

  it.each([
    ['inline', '![x](https://evil/x.png)'],
    ['by reference', '![x][r]\n\n[r]: https://evil/x.png'],
    ['inside a link', '[![x](https://evil/x.png)](https://ok.test)'],
  ])('does not render an image given %s', (_, source) => {
    const container = html(source)

    expect(container.querySelector('img')).toBeNull()
    expect(container.textContent).toContain('[image removed]')
    expect(container.innerHTML).not.toContain('x.png')
  })

  it.each([
    'javascript:alert(1)',
    'JaVaScRiPt:alert(1)',
    'data:text/html,hi',
    'mailto:a@b.test',
    '/relative',
    '//evil.test/x',
  ])('shows a %s link as plain text', (href) => {
    const container = html(`[click](${href})`)

    expect(container.querySelector('a')).toBeNull()
    expect(container.textContent).toBe('click')
  })

  it('opens a web link in a new tab without leaking the opener', () => {
    html('[docs](https://ok.test/page)')

    const link = screen.getByRole('link', { name: 'docs' })
    expect(link.getAttribute('href')).toBe('https://ok.test/page')
    expect(link.getAttribute('rel')).toBe('noopener noreferrer nofollow')
    expect(link.getAttribute('target')).toBe('_blank')
    expect(link.getAttribute('title')).toBe('https://ok.test/page')
  })

  it('does not render raw HTML', () => {
    const container = html('<img src="https://evil/x.png"> <script>alert(1)</script> <a href="https://evil">a</a>')

    expect(container.querySelector('img, script, a')).toBeNull()
  })

  it('renders lists, code and a scrollable table', () => {
    const container = html('- **one**\n\n`code`\n\n| a |\n|---|\n| 1 |')

    expect(container.querySelector('li strong')?.textContent).toBe('one')
    expect(container.querySelector('code')?.textContent).toBe('code')
    expect(container.querySelector('.md-table table td')?.textContent).toBe('1')
  })
})
