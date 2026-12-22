import type { ApprovalPreview } from '../chatReducer'

const money = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' })

const record = (value: unknown): Record<string, unknown> =>
  typeof value === 'object' && value !== null ? (value as Record<string, unknown>) : {}

const unreadable = 'unreadable item'

// A line that cannot be read keeps its place: a shorter list would look complete.
const line = (value: unknown) => {
  const { units, productName } = record(value)
  return typeof productName === 'string' && typeof units === 'number' ? `${units} × ${productName}` : unreadable
}

/** What the host read before it asked. The data is untrusted: it is only ever shown as text. */
export function OrderPreview({ preview }: { preview: ApprovalPreview }) {
  if (!preview.ok) {
    return (
      <p className="preview-note" role="note">
        {preview.note}
      </p>
    )
  }

  const { buyerName, total, status, lines } = record(preview.data)
  const items = Array.isArray(lines) ? lines.map(line) : lines === undefined ? [] : [unreadable]
  const rows = [
    ['Buyer', typeof buyerName === 'string' ? buyerName : null],
    ['Total', typeof total === 'number' ? money.format(total) : null],
    ['Status', typeof status === 'string' ? status : null],
    ['Items', items.length ? items.map((item, i) => <div key={i}>{item}</div>) : null],
  ].filter(([, value]) => value !== null)

  return (
    <>
      {rows.length ? (
        <div role="group" aria-label="Current order">
          <dl>
            {rows.map(([name, value]) => (
              <div key={name as string}>
                <dt>{name}</dt>
                <dd>{value}</dd>
              </div>
            ))}
          </dl>
        </div>
      ) : (
        <p className="preview-note" role="note">
          The preview has no order details, so check the request yourself before you approve.
        </p>
      )}
      <details>
        <summary>
          Raw preview: <code>{preview.tool}</code>
        </summary>
        <pre>{JSON.stringify(preview.data, null, 2)}</pre>
      </details>
    </>
  )
}
