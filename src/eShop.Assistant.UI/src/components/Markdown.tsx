import ReactMarkdown, { type Components } from 'react-markdown'
import remarkGfm from 'remark-gfm'

// The model's output is untrusted: prompt injection can make it write anything.
// Never add `rehype-raw` here, and never render an image: its URL can carry data out without a click.
const components: Components = {
  img: () => <span className="md-removed">[image removed]</span>,
  a: ({ href, children }) =>
    href && /^https?:\/\//i.test(href) ? (
      // The title shows where the link really goes, whatever its text says.
      <a href={href} title={href} target="_blank" rel="noopener noreferrer nofollow">
        {children}
      </a>
    ) : (
      <>{children}</>
    ),
  table: ({ children }) => (
    <div className="md-table">
      <table>{children}</table>
    </div>
  ),
}

const plugins = [remarkGfm]

export function Markdown({ text }: { text: string }) {
  return (
    <div className="markdown">
      <ReactMarkdown remarkPlugins={plugins} components={components}>
        {text}
      </ReactMarkdown>
    </div>
  )
}
