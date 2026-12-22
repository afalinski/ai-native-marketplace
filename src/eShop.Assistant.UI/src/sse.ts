export interface SseEvent {
  type: string
  data: unknown
}

/**
 * Parses the complete events out of `buffer + chunk`. Pass `rest` back as `buffer` with the next chunk.
 * An event whose data is not valid JSON is dropped.
 */
export function parseSse(chunk: string, buffer: string): { events: SseEvent[]; rest: string } {
  // A CR at the very end stays in `rest` and joins its LF on the next call.
  const blocks = (buffer + chunk).replace(/\r\n/g, '\n').split('\n\n')
  const rest = blocks.pop() ?? ''
  const events: SseEvent[] = []

  for (const block of blocks) {
    let type = 'message'
    const data: string[] = []

    for (const line of block.split('\n')) {
      if (line.startsWith(':')) continue

      const colon = line.indexOf(':')
      const field = colon < 0 ? line : line.slice(0, colon)
      const value = colon < 0 ? '' : line.slice(colon + 1).replace(/^ /, '')

      if (field === 'event') type = value
      else if (field === 'data') data.push(value)
    }

    if (data.length === 0) continue

    try {
      events.push({ type, data: JSON.parse(data.join('\n')) })
    } catch {
      // Malformed data must not break the stream.
    }
  }

  return { events, rest }
}
