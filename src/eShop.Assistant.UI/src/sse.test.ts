import { describe, expect, it } from 'vitest'
import { parseSse } from './sse'

describe('parseSse', () => {
  it('parses one event', () => {
    const { events, rest } = parseSse('event: text\ndata: {"delta":"Hi"}\n\n', '')

    expect(events).toEqual([{ type: 'text', data: { delta: 'Hi' } }])
    expect(rest).toBe('')
  })

  it('joins an event split across chunks', () => {
    const first = parseSse('event: text\ndata: {"del', '')
    expect(first.events).toEqual([])

    const second = parseSse('ta":"Hi"}\n\nevent: do', first.rest)
    expect(second.events).toEqual([{ type: 'text', data: { delta: 'Hi' } }])
    expect(second.rest).toBe('event: do')
  })

  it('ignores comment lines', () => {
    const { events } = parseSse(': keep-alive\n\n: note\nevent: done\ndata: {}\n\n', '')

    expect(events).toEqual([{ type: 'done', data: {} }])
  })

  it('handles CRLF line endings, also when a chunk ends between CR and LF', () => {
    const first = parseSse('event: done\r\ndata: {}\r\n\r', '')
    expect(first.events).toEqual([])

    const second = parseSse('\n', first.rest)
    expect(second.events).toEqual([{ type: 'done', data: {} }])
    expect(second.rest).toBe('')
  })

  it('joins multi-line data', () => {
    const { events } = parseSse('event: text\ndata: {"delta":\ndata: "Hi"}\n\n', '')

    expect(events).toEqual([{ type: 'text', data: { delta: 'Hi' } }])
  })

  it('passes unknown event types through', () => {
    const { events } = parseSse('event: heartbeat\ndata: {"n":1}\n\n', '')

    expect(events).toEqual([{ type: 'heartbeat', data: { n: 1 } }])
  })

  it('drops an event with malformed JSON and keeps the next one', () => {
    const { events } = parseSse('event: text\ndata: {oops\n\nevent: done\ndata: {}\n\n', '')

    expect(events).toEqual([{ type: 'done', data: {} }])
  })
})
