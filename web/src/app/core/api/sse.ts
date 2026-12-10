export interface SseMessage {
  event: string;
  data: string;
}

/**
 * Parses the complete Server-Sent Events in `text` (each ends with a blank line); an unfinished event at the end is
 * left for the next call. Only `event:` and `data:` fields are used.
 */
export function parseSse(text: string): SseMessage[] {
  const messages: SseMessage[] = [];
  const normalized = text.replace(/\r\n?/g, '\n');
  const complete = normalized.lastIndexOf('\n\n');
  if (complete < 0) return messages;

  for (const block of normalized.slice(0, complete).split('\n\n')) {
    let event = 'message';
    const data: string[] = [];
    for (const line of block.split('\n')) {
      if (line.startsWith('event:')) event = line.slice(6).trim();
      else if (line.startsWith('data:')) data.push(line.slice(5).replace(/^ /, ''));
    }
    if (data.length > 0) messages.push({ event, data: data.join('\n') });
  }
  return messages;
}
