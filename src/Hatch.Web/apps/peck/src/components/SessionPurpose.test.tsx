import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { SaveSessionOutcome } from '../keep/workSession';
import { findAll, flush } from './testHelpers';

/* There is no DOM here to render into, so `useState` is stood in for: each call keeps a slot, in order. */
let slots: unknown[] = [];
let at = 0;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useRef: () => ({ current: null }),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = typeof next === 'function' ? (next as (was: unknown) => unknown)(slots[index]) : next)];
  },
}));

const saveSession = vi.fn<(id: string, change: { purpose?: string }) => Promise<SaveSessionOutcome>>();
vi.mock('../keep', () => ({ keep: { saveSession: (id: string, change: { purpose?: string }) => saveSession(id, change) } }));

const { SessionPurpose } = await import('./SessionPurpose');

const tree = () => {
  at = 0;
  return SessionPurpose({ session: 'ws-1' });
};
const html = () => {
  at = 0;
  return renderToStaticMarkup(<SessionPurpose session="ws-1" />);
};
const type = (value: string) => findAll(tree(), 'input')[0].props.onChange({ target: { value } });
const save = async () => {
  await findAll(tree(), 'form')[0].props.onSubmit({ preventDefault() {} });
  await flush();
};
const aSession = (purpose: string | null) => ({ id: 'ws-1', startedAt: 1, endedAt: 2, purpose, notes: [], tickets: [], lines: [], seconds: 0, hours: 0, focus: null });

beforeEach(() => {
  slots = [];
  saveSession.mockReset().mockResolvedValue({ kind: 'ok', session: aSession('Fixing the door') });
});

describe('<SessionPurpose>', () => {
  it('asks What was it for? in a one-line box of 300 characters, with Save shut until something is typed', () => {
    const drawn = html();

    expect(drawn).toContain('<span>What was it for?</span>');
    expect(drawn).toMatch(/type="text"/);
    expect(drawn).toMatch(/maxLength="300"/);
    expect(findAll(tree(), 'button')[0].props.disabled).toBe(true);
  });

  it('saves the purpose for the session that ended, and keeps the saved line on the card', async () => {
    type('Fixing the door');
    await save();

    expect(saveSession).toHaveBeenCalledWith('ws-1', { purpose: 'Fixing the door' });
    expect(html()).toContain('For: Fixing the door');
  });

  it('sends nothing for a blank line', async () => {
    type('   ');
    await save();

    expect(saveSession).not.toHaveBeenCalled();
  });

  it('shows the sentence of a refusal, and keeps what was typed', async () => {
    saveSession.mockResolvedValue({ kind: 'refused', sentence: 'That is too long.' });
    type('Fixing the door');
    await save();

    const drawn = html();
    expect(drawn).toContain('<p role="alert" class="peck-clocked-in-sentence">That is too long.</p>');
    expect(drawn).toContain('value="Fixing the door"');
    expect(drawn).not.toContain('For:');
  });

  it('says a save needs signal in its own words', async () => {
    saveSession.mockResolvedValue({ kind: 'needs-signal' });
    type('x');
    await save();

    expect(html()).toContain('Saving the session needs signal.');
  });

  it('says so where the save itself threw', async () => {
    saveSession.mockRejectedValue(new Error('boom'));
    type('x');
    await save();

    expect(html()).toContain('Hatch could not do that. Try again.');
  });
});
