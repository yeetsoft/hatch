import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { WorkOutcome } from '../keep/workSession';
import { buttonLabelled, flush } from './testHelpers';

let slot: unknown = undefined;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (initial: unknown) => [slot === undefined ? initial : slot, (next: unknown) => (slot = next)],
}));

let state: { ready: boolean; session: { id: string; startedAt: string } | null } = { ready: true, session: null };
vi.mock('../lib/useWorkSession', () => ({ useWorkSession: () => ({ ...state, card: null, now: new Date() }) }));

const clockIn = vi.fn<(at?: string) => Promise<WorkOutcome>>();
vi.mock('../keep', () => ({ keep: { clockIn: (at?: string) => clockIn(at) } }));

const { ClockInButton } = await import('./ClockInButton');

const draw = () => renderToStaticMarkup(<ClockInButton />);

beforeEach(() => {
  slot = undefined;
  state = { ready: true, session: null };
  clockIn.mockReset().mockResolvedValue({ kind: 'ok' });
});

describe('<ClockInButton>', () => {
  it('is a Clock in button where the person is not clocked in', () => {
    expect(draw()).toContain('>Clock in<');
  });

  it('draws nothing while clocked in, or before the phone has been asked', () => {
    state = { ready: true, session: { id: 'ws-1', startedAt: '2026-12-05T09:00:00Z' } };
    expect(draw()).toBe('');

    state = { ready: false, session: null };
    expect(draw()).toBe('');
  });

  it('starts a session with one press', async () => {
    buttonLabelled(ClockInButton({}), 'Clock in')!.props.onClick();
    await flush();

    expect(clockIn).toHaveBeenCalledTimes(1);
    expect(clockIn).toHaveBeenCalledWith(undefined);
    expect(draw()).not.toContain('role="alert"');
  });

  it('says it needs signal where there is none', async () => {
    clockIn.mockResolvedValue({ kind: 'needs-signal' });

    buttonLabelled(ClockInButton({}), 'Clock in')!.props.onClick();
    await flush();

    expect(draw()).toContain('Clocking in needs signal.');
  });

  it('shows the sentence of a refusal', async () => {
    clockIn.mockResolvedValue({ kind: 'refused', sentence: 'Time tracking is off.' });

    buttonLabelled(ClockInButton({}), 'Clock in')!.props.onClick();
    await flush();

    expect(draw()).toContain('Time tracking is off.');
  });
});
