import { parseSse } from './sse';

describe('parseSse', () => {
  it('returns complete events and leaves an unfinished one', () => {
    const text = 'event: field\ndata: {"name":"headword"}\n\nevent: done\ndata: {"id"';

    expect(parseSse(text)).toEqual([{ event: 'field', data: '{"name":"headword"}' }]);
  });

  it('handles CRLF, multi-line data, and the default event name', () => {
    expect(parseSse('data: a\r\ndata: b\r\n\r\nevent: reset\ndata: {}\n\n')).toEqual([
      { event: 'message', data: 'a\nb' },
      { event: 'reset', data: '{}' },
    ]);
  });

  it('returns nothing before the first blank line', () => {
    expect(parseSse('event: field\ndata: {}')).toEqual([]);
  });
});
