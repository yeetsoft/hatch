import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { WorkOutcome } from '../keep/workSession';
import { formatTime } from '../lib/formatTime';
import { buttonLabelled, findAll, flush } from './testHelpers';

/* One slot of state, so the component can be called and read without a DOM, as ClockSwitch.test.tsx does. */
let slot: unknown = undefined;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (initial: unknown) => [slot === undefined ? initial : slot, (next: unknown) => (slot = next)],
}));

const NOW = new Date(2026, 11, 5, 14, 30, 0);
let state: { ready: boolean; session: { id: string; startedAt: string } | null; card: null; now: Date } = { ready: true, session: null, card: null, now: NOW };
vi.mock('../lib/useWorkSession', () => ({ useWorkSession: () => state }));

const clockOut = vi.fn<(at?: string) => Promise<WorkOutcome>>();
const moveWorkStart = vi.fn<(at: string) => Promise<WorkOutcome>>();
vi.mock('../keep', () => ({ keep: { clockOut: (at?: string) => clockOut(at), moveWorkStart: (at: string) => moveWorkStart(at) } }));

// The bar reads the address, to leave its note button off the note form, and goes there with `go`.
let route: { kind: string } = { kind: 'list' };
const go = vi.fn();
vi.mock('../lib/useRoute', () => ({ useRoute: () => route, go: (path: string) => go(path) }));

const { ClockedInBar } = await import('./ClockedInBar');

const ago = (ms: number) => new Date(NOW.getTime() - ms).toISOString();
const clockedIn = (startedAt: string) => (state = { ready: true, session: { id: 'ws-1', startedAt }, card: null, now: NOW });
const draw = () => renderToStaticMarkup(<ClockedInBar />);

beforeEach(() => {
  slot = undefined;
  route = { kind: 'list' };
  go.mockReset();
  clockOut.mockReset().mockResolvedValue({ kind: 'ok' });
  moveWorkStart.mockReset().mockResolvedValue({ kind: 'ok' });
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
});

describe('<ClockedInBar>', () => {
  it('draws nothing where there is no session', () => {
    state = { ready: true, session: null, card: null, now: NOW };

    expect(draw()).toBe('');
  });

  it('says Clocked in, when it started and how long it has run, in hours and minutes', () => {
    const startedAt = ago((2 * 60 + 5) * 60_000);
    clockedIn(startedAt);

    const html = draw();

    expect(html).toContain('Clocked in');
    expect(html).toContain(`since <span class="peck-count">${formatTime(Date.parse(startedAt))}</span>`);
    expect(html).toContain('>2h 5m<');
    expect(html).toContain('>Clock out<');
  });

  it('makes the since-and-elapsed line a link to the Time page, taken in place on a plain click only', () => {
    clockedIn(ago(60 * 60_000));
    go.mockClear();

    const link = findAll(ClockedInBar(), 'a')[0];
    const plain = vi.fn();
    link.props.onClick({ button: 0, preventDefault: plain });
    const modified = vi.fn();
    link.props.onClick({ button: 0, ctrlKey: true, preventDefault: modified });

    expect(link.props.href).toBe('/peck/time');
    expect(plain).toHaveBeenCalled();
    expect(go).toHaveBeenCalledExactlyOnceWith('/peck/time');
    expect(modified).not.toHaveBeenCalled();
    expect(draw()).toMatch(/<a class="peck-clocked-in-line" href="\/peck\/time">.*Clocked in.*>1h 0m<.*<\/a>/);
  });

  it('offers What did you just do?, which opens the note form', () => {
    clockedIn(ago(60 * 60_000));

    expect(draw()).toContain('>What did you just do?<');
    buttonLabelled(ClockedInBar(), 'What did you just do?')!.props.onClick();

    expect(go).toHaveBeenCalledWith('/peck/note');
  });

  it('does not draw What did you just do? on the note form itself, and keeps the rest', () => {
    clockedIn(ago(60 * 60_000));
    route = { kind: 'note' };

    const html = draw();

    expect(html).not.toContain('What did you just do?');
    expect(html).toContain('>Clock out<');
  });

  it('offers Started earlier? beside it, three buttons for the first ten minutes', () => {
    clockedIn(ago(2 * 60_000));

    const html = draw();

    expect(html).toContain('>What did you just do?<');
    expect(html).toContain('>Started earlier?<');
    expect(html).toContain('>Clock out<');
  });

  it('offers Started earlier? only while the session is under ten minutes old', () => {
    clockedIn(ago(9 * 60_000));
    expect(draw()).toContain('Started earlier?');

    clockedIn(ago(10 * 60_000));
    expect(draw()).not.toContain('Started earlier?');
  });

  it('ends the session with one press, sending nothing but the call', async () => {
    clockedIn(ago(60 * 60_000));

    buttonLabelled(ClockedInBar(), 'Clock out')!.props.onClick();
    await flush();

    expect(clockOut).toHaveBeenCalledTimes(1);
    expect(clockOut).toHaveBeenCalledWith(undefined);
  });

  it('says it needs signal where there is none, and does nothing else', async () => {
    clockedIn(ago(60 * 60_000));
    clockOut.mockResolvedValue({ kind: 'needs-signal' });

    buttonLabelled(ClockedInBar(), 'Clock out')!.props.onClick();
    await flush();

    const html = draw();
    expect(html).toContain('Clocking out needs signal.');
    // It still counts, from the start the phone holds.
    expect(html).toContain('>1h 0m<');
    expect(html).toContain('>Clock out<');
  });

  it('shows the sentence of a refusal and keeps the session as it was', async () => {
    clockedIn(ago(60 * 60_000));
    clockOut.mockResolvedValue({ kind: 'refused', sentence: 'You are not clocked in.' });

    buttonLabelled(ClockedInBar(), 'Clock out')!.props.onClick();
    await flush();

    expect(draw()).toContain('You are not clocked in.');
  });

  describe('Started earlier?', () => {
    it('takes a time of day, and moves the start to its latest moment at or before now', async () => {
      clockedIn(ago(2 * 60_000));
      buttonLabelled(ClockedInBar(), 'Started earlier?')!.props.onClick();
      expect(draw()).toMatch(/<input[^>]*type="time"/);

      slot = { ...(slot as object), value: '13:45' };
      const form = findAll(ClockedInBar(), 'form')[0];
      form.props.onSubmit({ preventDefault() {} });
      await flush();

      expect(moveWorkStart).toHaveBeenCalledWith(new Date(2026, 11, 5, 13, 45).toISOString());
    });

    it('reads a time ahead of now as yesterday’s', async () => {
      clockedIn(ago(2 * 60_000));
      buttonLabelled(ClockedInBar(), 'Started earlier?')!.props.onClick();
      slot = { ...(slot as object), value: '23:15' };

      findAll(ClockedInBar(), 'form')[0].props.onSubmit({ preventDefault() {} });
      await flush();

      expect(moveWorkStart).toHaveBeenCalledWith(new Date(2026, 11, 4, 23, 15).toISOString());
    });

    it('shows the sentence of a refusal and changes nothing', async () => {
      clockedIn(ago(2 * 60_000));
      moveWorkStart.mockResolvedValue({ kind: 'refused', sentence: 'That would run into another session.' });
      buttonLabelled(ClockedInBar(), 'Started earlier?')!.props.onClick();
      slot = { ...(slot as object), value: '09:00' };

      findAll(ClockedInBar(), 'form')[0].props.onSubmit({ preventDefault() {} });
      await flush();

      const html = draw();
      expect(html).toContain('That would run into another session.');
      expect(html).toContain('>0h 2m<');
    });

    it('says it needs signal, and does nothing else', async () => {
      clockedIn(ago(2 * 60_000));
      moveWorkStart.mockResolvedValue({ kind: 'needs-signal' });
      buttonLabelled(ClockedInBar(), 'Started earlier?')!.props.onClick();
      slot = { ...(slot as object), value: '09:00' };

      findAll(ClockedInBar(), 'form')[0].props.onSubmit({ preventDefault() {} });
      await flush();

      expect(draw()).toContain('Moving the start needs signal.');
    });

    it('sends nothing until a time is given', () => {
      clockedIn(ago(2 * 60_000));
      buttonLabelled(ClockedInBar(), 'Started earlier?')!.props.onClick();

      findAll(ClockedInBar(), 'form')[0].props.onSubmit({ preventDefault() {} });

      expect(moveWorkStart).not.toHaveBeenCalled();
      expect(draw()).toContain('Say a time first.');
    });
  });

  describe('a session that ran more than 24 hours', () => {
    const startedAt = new Date(2026, 11, 1, 9, 0).toISOString();

    it('asks when it ended, and ends nothing until it is told', () => {
      clockedIn(startedAt);

      const html = draw();

      expect(html).toContain('more than 24 hours');
      expect(html).toMatch(/<input[^>]*type="datetime-local"/);
      expect(html).toContain('min="2026-12-01T09:00"');
      // No later than 24 hours after the start, which is before now.
      expect(html).toContain('max="2026-12-02T09:00"');
      expect(html).toMatch(/<button[^>]*disabled=""[^>]*>Clock out<\/button>/);

      findAll(ClockedInBar(), 'form')[0].props.onSubmit({ preventDefault() {} });
      expect(clockOut).not.toHaveBeenCalled();
    });

    it('carries the time given as `endedAt`', async () => {
      clockedIn(startedAt);
      findAll(ClockedInBar(), 'input')[0].props.onChange({ target: { value: '2026-12-01T17:30' } });

      findAll(ClockedInBar(), 'form')[0].props.onSubmit({ preventDefault() {} });
      await flush();

      expect(clockOut).toHaveBeenCalledWith(new Date(2026, 11, 1, 17, 30).toISOString());
    });

    it('refuses a time past 24 hours on, in a sentence, before sending', () => {
      clockedIn(startedAt);
      findAll(ClockedInBar(), 'input')[0].props.onChange({ target: { value: '2026-12-04T09:00' } });

      findAll(ClockedInBar(), 'form')[0].props.onSubmit({ preventDefault() {} });

      expect(clockOut).not.toHaveBeenCalled();
      expect(draw()).toContain('more than 24 hours after you clocked in');
    });
  });
});
