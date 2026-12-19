import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { giveRunnerBack } from '../lib/giveRunnerBack';
import { RunnerTakeoverCard } from './RunnerTakeoverCard';
import type { Runner, RunnerTakenOver } from '../types';

vi.mock('../lib/clientLogger', () => ({ clientLogger: { error: () => {} } }));

const calls = vi.hoisted(() => ({ order: [] as string[] }));
vi.mock('../api/client', () => ({
  deleteRunnerTakeover: vi.fn(async (name: string) => {
    calls.order.push(`delete ${name}`);
  }),
}));
vi.mock('../lib/assistantSeen', () => ({
  announceAssistantSeen: vi.fn(() => {
    calls.order.push('announce');
  }),
}));

const held = (over: Partial<RunnerTakenOver> = {}): RunnerTakenOver => ({
  by: 'Ada',
  since: '2026-09-08T11:58:00Z',
  state: 'held',
  canGiveBack: true,
  conversationId: null,
  conversationTitle: null,
  ...over,
});
const runner = (over: Partial<Runner> = {}) => ({ name: 'Nimbus', takenOver: held(), ...over }) as unknown as Runner;
const draw = (r: Runner) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <RunnerTakeoverCard runner={r} reload={async () => {}} />
    </MemoryRouter>,
  );

describe('the takeover band', () => {
  it('is nothing for a runner no conversation holds', () => {
    expect(draw(runner({ takenOver: null }))).toBe('');
    expect(draw(runner({ takenOver: undefined }))).toBe('');
  });

  it('says who holds it, since when, and that its loop takes no ticket', () => {
    const html = draw(runner());

    expect(html).toContain('hatch-takeover-band');
    expect(html).toMatch(/Taken over by Ada since [^.]+\. Its loop takes no ticket until it is given back\./);
  });

  it('has Give back only where the caller may and it is held', () => {
    expect(draw(runner())).toContain('Give back');
    expect(draw(runner({ takenOver: held({ canGiveBack: false }) }))).not.toContain('Give back');
    expect(draw(runner({ takenOver: held({ state: 'returning' }) }))).not.toContain('Give back');
  });

  it('says its open turn stops, beside the button alone', () => {
    expect(draw(runner())).toContain('open turn');
    expect(draw(runner({ takenOver: held({ canGiveBack: false }) }))).not.toContain('open turn');
  });

  it('says its loop is putting its tree right while it is given back', () => {
    const html = draw(runner({ takenOver: held({ state: 'returning' }) }));

    expect(html).toContain('Being given back. Its loop is putting its tree right.');
    expect(html).not.toContain('takes no ticket');
  });

  it('links the conversation only where its id is set, by title or by a plain label', () => {
    expect(draw(runner())).not.toContain('href=');

    const titled = draw(runner({ takenOver: held({ conversationId: 'c-1', conversationTitle: 'Ship the runner page' }) }));
    expect(titled).toContain('href="/assistant/c-1"');
    expect(titled).toContain('>Ship the runner page</a>');

    expect(draw(runner({ takenOver: held({ conversationId: 'c-1' }) }))).toContain('>Open the conversation</a>');
  });

  it('keeps the link where the caller cannot give it back', () => {
    const html = draw(runner({ takenOver: held({ canGiveBack: false, conversationId: 'c-1' }) }));

    expect(html).toContain('href="/assistant/c-1"');
    expect(html).not.toContain('Give back');
  });
});

describe('giving a runner back', () => {
  beforeEach(() => {
    calls.order.length = 0;
  });

  it('gives it back, tells the Assistant, then reads the runner again', async () => {
    const reload = vi.fn(async () => {
      calls.order.push('reload');
    });

    expect(await giveRunnerBack('Nimbus', reload)).toBeNull();
    expect(calls.order).toEqual(['delete Nimbus', 'announce', 'reload']);
  });

  it('returns a refusal, tells nobody, and still reads the runner again', async () => {
    const client = await import('../api/client');
    vi.mocked(client.deleteRunnerTakeover).mockRejectedValueOnce(new Error('no takeover is open'));
    const reload = vi.fn(async () => {
      calls.order.push('reload');
    });

    expect(await giveRunnerBack('Nimbus', reload)).toContain('no takeover is open');
    expect(calls.order).toEqual(['reload']);
  });

  it('says so when the read after a give-back fails', async () => {
    const reload = vi.fn(async () => {
      throw new Error('could not read');
    });

    expect(await giveRunnerBack('Nimbus', reload)).toContain('could not read');
    expect(calls.order).toEqual(['delete Nimbus', 'announce']);
  });
});
