import ReactMarkdown, { type Components } from 'react-markdown'
import remarkGfm from 'remark-gfm'

// The model's output is untrusted: prompt injection can make it write anything.
// Never add `rehype-raw` here, never render an image (its URL can carry data out without a click) and never render a
// link (one click would do the same). The user sees where a link points and can copy it.
const components: Components = {
  img: () => <span className="md-removed">[image removed]</span>,
  a: ({ href, children }) => {
    if (!href || !/^https?:\/\//i.test(href)) {
      return <>{children}</>
    }

    const url = <span className="md-url">{href}</span>
    return (
      <span className="md-link">
        {children === href ? url : <>{children} ({url})</>}
      </span>
    )
  },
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
