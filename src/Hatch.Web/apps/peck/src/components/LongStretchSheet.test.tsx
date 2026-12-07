import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { OwedShown } from '../keep';
import { LongStretchBody } from './LongStretchSheet';

const AT = Date.UTC(2026, 11, 5, 9, 0);
const LONG = 2 * 60 * 60;

const owed = (more: Partial<OwedShown> = {}): OwedShown => ({
  id: 'o1',
  list: 'AAA',
  todo: 'AAA-1',
  title: 'Draft the scope note',
  startedAt: AT,
  endedAt: AT + (LONG + 300) * 1000,
  lastActiveAt: AT + LONG * 1000,
  ranSeconds: LONG + 300,
  ...more,
});

/** The words of each button, in the order drawn. */
const buttons = (markup: string) => [...markup.matchAll(/<button[^>]*>([^<]*)<\/button>/g)].map((match) => match[1]);

const body = (row: OwedShown = owed(), now = AT + (LONG + 300) * 1000) => renderToStaticMarkup(<LongStretchBody owed={row} now={now} onAnswer={() => {}} />);

describe('<LongStretchBody>', () => {
  it('says the todo’s title and how long it ran', () => {
    expect(body()).toContain('“Draft the scope note” ran 2 h 05 min.');
  });

  it('offers three answers, with the range not yet open', () => {
    expect(buttons(body())).toEqual(['All of it', 'It ended earlier', 'None of it']);
  });

  it('has no range input until It ended earlier is pressed', () => {
    expect(body()).not.toContain('type="range"');
  });
});
