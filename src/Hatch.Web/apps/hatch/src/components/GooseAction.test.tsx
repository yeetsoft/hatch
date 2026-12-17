import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { GooseAction } from './GooseAction';
import type { GooseAction as Action } from '../types';

/* No DOM here: react-dom/server inside a router, as AttentionHuman.test.tsx
   reads. What it pins is where each row links and whether it names a press. */
const NOW = new Date('2026-10-18T12:00:00Z');
const ago = (minutes: number): string => new Date(NOW.getTime() - minutes * 60_000).toISOString();

const pause = (over: Partial<Action> = {}): Action => ({
  kind: 'pause',
  at: ago(12),
  state: 'standing',
  line: 'Three stalls in a row',
  runner: 'runner-a',
  where: 'host-1:/work/hatch',
  endedAt: null,
  issueKey: null,
  issueTitle: null,
  runners: null,
  answer: null,
  answeredBy: null,
  ...over,
});

const question = (over: Partial<Action> = {}): Action =>
  pause({
    kind: 'question',
    state: 'open',
    line: 'Is this human work?',
    runner: null,
    where: null,
    issueKey: 'HA-12',
    issueTitle: 'Pick a colour',
    runners: ['runner-a'],
    ...over,
  });

const html = (a: Action): string =>
  renderToStaticMarkup(
    <MemoryRouter>
      <GooseAction action={a} now={NOW} />
    </MemoryRouter>,
  );

describe('GooseAction', () => {
  it('links a standing pause to its runner, with the press words', () => {
    const out = html(pause());
    expect(out).toContain('href="/runners/runner-a"');
    expect(out).toContain("Lift pause on the runner&#x27;s page");
    expect(out).toContain('runner-a paused by the board, 12 minutes ago');
    expect(out).toContain('Standing');
    expect(out).toContain('Three stalls in a row');
    expect(out).toContain('host-1:/work/hatch');
  });

  it('links an ended pause to the same place without press words', () => {
    const out = html(pause({ state: 'ended', endedAt: ago(3) }));
    expect(out).toContain('href="/runners/runner-a"');
    expect(out).toContain('>runner-a</a>');
    expect(out).toContain('Ended 3 minutes ago');
    expect(out).not.toContain('Lift pause');
    expect(out).not.toContain('Standing');
  });

  it('links an open question to its ticket, with the press words and the ticket title', () => {
    const out = html(question());
    expect(out).toContain('href="/issues/HA-12"');
    expect(out).toContain('Answer on the ticket');
    expect(out).toContain('HA-12 asked whether it is human work, 12 minutes ago');
    expect(out).toContain('Pick a colour');
    expect(out).toContain('Open');
  });

  it('shows what an answered question was answered and by whom, without press words', () => {
    const out = html(question({ state: 'answered', answer: 'Yes', answeredBy: 'Sam' }));
    expect(out).toContain('href="/issues/HA-12"');
    expect(out).toContain('>HA-12</a>');
    expect(out).toContain('Answered &quot;Yes&quot; by Sam');
    expect(out).not.toContain('Answer on the ticket');
  });
});
