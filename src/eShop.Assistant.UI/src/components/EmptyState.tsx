import { LogoIcon } from './icons'

const catalog = [
  'Is the Trail Guide Map in stock?',
  'What hiking boots do you have?',
  'Show me tents in the catalog',
]

const support = [
  'Which orders are stuck?',
  'Find orders for Jane Fox',
  'Summarise buyer Priya Nair',
  'Is the Trail Guide Map in stock?',
]

interface Props {
  /** Unknown until the host has answered. */
  role: string | null
  onPick: (text: string) => void
}

export function EmptyState({ role, onPick }: Props) {
  return (
    <div className="empty">
      <LogoIcon />
      <h2>How can I help?</h2>
      <p>
        {role === 'support'
          ? 'Ask about orders, buyers or the catalog.'
          : 'Ask about the products in the catalog.'}
      </p>
      {role && (
        <ul aria-label="Suggestions">
          {(role === 'support' ? support : catalog).map((text) => (
            <li key={text}>
              <button type="button" className="suggestion" onClick={() => onPick(text)}>
                {text}
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
