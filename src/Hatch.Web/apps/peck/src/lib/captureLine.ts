/** The longest title Hatch keeps (`EfHatchIssue.MaxTitleLength`), checked here so the bar never sends a line it will be refused for. */
export const TITLE_MOST = 300;

/** What a line too long is told, under the bar. */
export const TOO_LONG = `A todo's title can be at most ${TITLE_MOST} characters. Shorten it and try again.`;

/** What pressing Enter on a line comes to: nothing, a sentence and the text left as typed, or one todo. */
export type CaptureOutcome = { kind: 'nothing' } | { kind: 'refused'; sentence: string } | { kind: 'make'; title: string };

/**
 * What the capture bar does with `typed`. A line of nothing but spaces makes
 * nothing and says nothing; a line over the limit, once trimmed, is refused
 * with a sentence; any other line is the title of one new todo, trimmed.
 */
export function captureOutcome(typed: string): CaptureOutcome {
  const title = typed.trim();
  if (title === '') return { kind: 'nothing' };
  if (title.length > TITLE_MOST) return { kind: 'refused', sentence: TOO_LONG };
  return { kind: 'make', title };
}

/** What a todo made from the bar says it came from. Meeting mode sets `meeting` instead. */
export const CAPTURE_SOURCE = { kind: 'other' } as const;
