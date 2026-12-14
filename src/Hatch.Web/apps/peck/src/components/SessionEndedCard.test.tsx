import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { WorkOutcome } from '../keep/workSession';
import { buttonLabelled, findAll, flush } from './testHelpers';

let slot: unknown = undefined;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (initial: unknown) => [slot === undefined ? initial : slot, (next: unknown) => (slot = next)],
}));

let card: { id: string; startedAt: string; endedAt: string } | null = null;
vi.mock('../lib/useWorkSession', () => ({ useWorkSession: () => ({ ready: true, session: null, card, now: new Date() }) }));

const moveWorkEnd = vi.fn<(at: string) => Promise<WorkOutcome>>();
const doneWithSession = vi.fn();
vi.mock('../keep', () => ({ keep: { moveWorkEnd: (at: string) => moveWorkEnd(at), doneWithSession: () => doneWithSession() } }));

vi.mock('./SessionPurpose', () => ({ SessionPurpose: ({ session }: { session: string }) => `the purpose line for ${session}` }));

vi.mock('./SessionPurpose', () => ({ SessionPurpose: ({ session }: { session: string }) => `the purpose line for ${session}` }));

const { SessionEndedCard } = await import('./SessionEndedCard');

const draw = () => renderToStaticMarkup(<SessionEndedCard />);

beforeEach(() => {
  slot = undefined;
  moveWorkEnd.mockReset().mockResolvedValue({ kind: 'ok' });
  doneWithSession.mockReset();
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date(2026, 11, 5, 14, 30));
  card = { id: 'ws-1', startedAt: new Date(2026, 11, 5, 9, 0).toISOString(), endedAt: new Date(2026, 11, 5, 11, 5).toISOString() };
});

describe('<SessionEndedCard>', () => {
  it('draws nothing where no session has just ended', () => {
    card = null;

    expect(draw()).toBe('');
  });

  it('says how long the session ran, with It ended earlier and Done', () => {
    const html = draw();

    expect(html).toContain('That session ran <span class="peck-count">2h 5m</span>');
    expect(html).toContain('>It ended earlier<');
    expect(html).toContain('>Done<');
  });

  it('asks what the session was for, for the session that ended', () => {
    expect(draw()).toContain('the purpose line for ws-1');
  });

  it('puts the purpose line away while the end is being moved', () => {
    buttonLabelled(SessionEndedCard(), 'It ended earlier')!.props.onClick();

    expect(draw()).not.toContain('the purpose line');
  });

  it('asks what the session was for, for the session that ended', () => {
    expect(draw()).toContain('the purpose line for ws-1');
  });

  it('puts the purpose line away while the end is being moved', () => {
    buttonLabelled(SessionEndedCard(), 'It ended earlier')!.props.onClick();

    expect(draw()).not.toContain('the purpose line');
  });

  it('is put away by Done', () => {
    buttonLabelled(SessionEndedCard(), 'Done')!.props.onClick();

    expect(doneWithSession).toHaveBeenCalledTimes(1);
  });

  it('moves the end to a time between the start and now', async () => {
    buttonLabelled(SessionEndedCard(), 'It ended earlier')!.props.onClick();
    expect(draw()).toMatch(/<input[^>]*type="time"/);
    slot = { ...(slot as object), value: '10:15' };

    await findAll(SessionEndedCard(), 'form')[0].props.onSubmit({ preventDefault() {} });

    expect(moveWorkEnd).toHaveBeenCalledWith(new Date(2026, 11, 5, 10, 15).toISOString());
  });

  it('refuses a time before the start in a sentence, and sends nothing', async () => {
    buttonLabelled(SessionEndedCard(), 'It ended earlier')!.props.onClick();
    slot = { ...(slot as object), value: '08:00' };

    await findAll(SessionEndedCard(), 'form')[0].props.onSubmit({ preventDefault() {} });

    expect(moveWorkEnd).not.toHaveBeenCalled();
    expect(draw()).toContain('That is before you clocked in.');
  });

  it('says it needs signal, and does nothing else', async () => {
    moveWorkEnd.mockResolvedValue({ kind: 'needs-signal' });
    buttonLabelled(SessionEndedCard(), 'It ended earlier')!.props.onClick();
    slot = { ...(slot as object), value: '10:15' };

    await findAll(SessionEndedCard(), 'form')[0].props.onSubmit({ preventDefault() {} });
    await flush();

    expect(draw()).toContain('Moving the end needs signal.');
    expect(doneWithSession).not.toHaveBeenCalled();
  });

  it('shows the sentence of a refusal', async () => {
    moveWorkEnd.mockResolvedValue({ kind: 'refused', sentence: 'A session ends no earlier than it starts.' });
    buttonLabelled(SessionEndedCard(), 'It ended earlier')!.props.onClick();
    slot = { ...(slot as object), value: '10:15' };

    await findAll(SessionEndedCard(), 'form')[0].props.onSubmit({ preventDefault() {} });
    await flush();

    expect(draw()).toContain('A session ends no earlier than it starts.');
  });
});
