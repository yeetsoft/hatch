import { beforeEach, describe, expect, it, vi } from 'vitest';

/* No DOM test environment exists, so `react` is stubbed with just enough of a
   runtime to run the hook again and again as a component would - the same
   shape lib/useConsole.test.tsx's own `rt` takes, extended with a real
   `useState` (persisted in a slot, not inert) since this hook's own state is
   what each test is driving across a `send` or a `stop`. */
const rt = vi.hoisted(() => {
  type Slot = { value?: unknown; deps?: unknown[]; cleanup?: unknown };
  return { slots: [] as Slot[], at: 0, queued: [] as (() => void)[] };
});

vi.mock('react', () => ({
  useState: (initial: unknown) => {
    const i = rt.at;
    rt.slots[i] ??= { value: typeof initial === 'function' ? (initial as () => unknown)() : initial };
    rt.at += 1;
    const slot = rt.slots[i];
    const set = (next: unknown) => {
      slot.value = typeof next === 'function' ? (next as (prev: unknown) => unknown)(slot.value) : next;
    };
    return [slot.value, set];
  },
  useEffect: (effect: () => unknown, deps?: unknown[]) => {
    const i = rt.at;
    rt.slots[i] ??= {};
    rt.at += 1;
    const slot = rt.slots[i];
    const same = slot.deps && deps && slot.deps.length === deps.length && slot.deps.every((d, idx) => Object.is(d, deps[idx]));
    if (same) return;
    rt.queued.push(() => {
      if (typeof slot.cleanup === 'function') slot.cleanup();
      slot.deps = deps;
      slot.cleanup = effect();
    });
  },
}));

vi.mock('../api/client', () => ({
  startConversation: vi.fn(),
  sendConversationMessage: vi.fn(),
  stopConversation: vi.fn(),
}));

import { startConversation, sendConversationMessage, stopConversation } from '../api/client';
import { NEW, useAssistantComposer, type AssistantComposerInput } from './useAssistantComposer';

const runner = {
  name: 'Nimbus',
  state: 'idle' as const,
  where: null,
  agent: null,
  claimKey: null,
  why: null,
  lastSeenAt: null,
  live: true,
  paused: false,
  exhaustedUntil: null,
  agentDownKind: null,
  revoked: false,
};

/** One render: the hook runs, then the effects it queued, as
    lib/useConsole.test.tsx's own `Page` does for `useConsoleHost`. */
function Render(input: AssistantComposerInput) {
  rt.at = 0;
  rt.queued = [];
  const result = useAssistantComposer(input);
  rt.queued.forEach((f) => f());
  return result;
}

function input(over: Partial<AssistantComposerInput> = {}): AssistantComposerInput {
  return {
    key: NEW,
    openId: undefined,
    runner,
    lastEvent: 0,
    restart: vi.fn(),
    reload: vi.fn().mockResolvedValue(undefined),
    onStarted: vi.fn(),
    ...over,
  };
}

describe('useAssistantComposer', () => {
  beforeEach(() => {
    rt.slots = [];
    vi.mocked(startConversation).mockReset().mockResolvedValue({ id: 'c1' });
    vi.mocked(sendConversationMessage).mockReset().mockResolvedValue(undefined);
    vi.mocked(stopConversation).mockReset().mockResolvedValue(undefined);
  });

  it('starts empty, with nothing pending', () => {
    const composer = Render(input());
    expect(composer.draft).toBe('');
    expect(composer.unsent).toBeNull();
    expect(composer.error).toBeNull();
    expect(composer.sending).toBe(false);
  });

  it('holds what is typed until it is sent', () => {
    Render(input());
    Render(input()).setDraft('Why has it not moved');
    expect(Render(input()).draft).toBe('Why has it not moved');
  });

  it('starts a conversation for the first message, then follows it', async () => {
    const onStarted = vi.fn();
    const reload = vi.fn().mockResolvedValue(undefined);
    Render(input({ onStarted, reload })).setDraft('Why?');
    await Render(input({ onStarted, reload })).send();

    expect(startConversation).toHaveBeenCalledWith('Nimbus');
    expect(sendConversationMessage).toHaveBeenCalledWith('c1', 'Why?');
    expect(onStarted).toHaveBeenCalledWith('c1');
    expect(reload).toHaveBeenCalled();

    // The page navigates once `onStarted` names the new conversation - the
    // next render's `key` and `openId` follow it there.
    const after = Render(input({ key: 'c1', openId: 'c1', onStarted, reload }));
    expect(after.draft).toBe('');
    expect(after.unsent).toBe('Why?');
  });

  it('hands the runner the issue in view with a typed first message', async () => {
    const onStarted = vi.fn();
    Render(input({ onStarted, subject: 'HA-1' })).setDraft('Why?');
    await Render(input({ onStarted, subject: 'HA-1' })).send();

    expect(sendConversationMessage).toHaveBeenCalledWith('c1', 'Why?', 'HA-1');
  });

  it('adds nothing for a suggestion, an open conversation, or no issue in view', async () => {
    await Render(input({ subject: 'HA-1' })).send('Ask about HA-1');
    expect(sendConversationMessage).toHaveBeenLastCalledWith('c1', 'Ask about HA-1');

    const base = { key: 'c1', openId: 'c1', subject: 'HA-1' };
    Render(input(base)).setDraft('Again?');
    await Render(input(base)).send();
    expect(sendConversationMessage).toHaveBeenLastCalledWith('c1', 'Again?');

    Render(input({ subject: null })).setDraft('Hello');
    await Render(input({ subject: null })).send();
    expect(sendConversationMessage).toHaveBeenLastCalledWith('c1', 'Hello');
  });

  it('sends a suggestion\'s own words and leaves what was typed alone', async () => {
    const onStarted = vi.fn();
    Render(input({ onStarted })).setDraft('half a thought');
    await Render(input({ onStarted })).send('Ask about HA-1');

    expect(startConversation).toHaveBeenCalledWith('Nimbus');
    expect(sendConversationMessage).toHaveBeenCalledWith('c1', 'Ask about HA-1');
    expect(onStarted).toHaveBeenCalledWith('c1');
    expect(Render(input({ onStarted })).draft).toBe('half a thought');
  });

  it('restarts the thread rather than starting another, for an open conversation', async () => {
    const restart = vi.fn();
    const base = { key: 'c1', openId: 'c1', restart };
    Render(input(base)).setDraft('Again?');
    await Render(input(base)).send();

    expect(startConversation).not.toHaveBeenCalled();
    expect(sendConversationMessage).toHaveBeenCalledWith('c1', 'Again?');
    expect(restart).toHaveBeenCalled();
  });

  it('sends nothing for a blank draft, or with no runner to start one on', async () => {
    Render(input({ runner: null })).setDraft('   ');
    await Render(input({ runner: null })).send();
    expect(sendConversationMessage).not.toHaveBeenCalled();

    Render(input({ runner: null })).setDraft('Hello');
    await Render(input({ runner: null })).send();
    expect(startConversation).not.toHaveBeenCalled();
  });

  it('clears what is pending once the next event arrives after it, and not before', async () => {
    const restart = vi.fn();
    const reload = vi.fn().mockResolvedValue(undefined);
    const base = { key: 'c1', openId: 'c1', restart, reload };

    Render(input({ ...base, lastEvent: 5 })).setDraft('Hi');
    await Render(input({ ...base, lastEvent: 5 })).send();

    expect(Render(input({ ...base, lastEvent: 5 })).unsent).toBe('Hi');
    expect(Render(input({ ...base, lastEvent: 6 })).unsent).toBeNull();
  });

  it('puts the draft back, ahead of anything typed since, when the send is refused', async () => {
    vi.mocked(sendConversationMessage).mockRejectedValue(new Error('a turn is already running'));
    const onStarted = vi.fn();
    const reload = vi.fn().mockResolvedValue(undefined);
    const base = { key: 'c1', openId: 'c1', onStarted, reload };

    Render(input(base)).setDraft('One more thing');
    await Render(input(base)).send();

    const after = Render(input(base));
    expect(after.draft).toBe('One more thing');
    expect(after.error).toBe('a turn is already running');
    expect(after.unsent).toBeNull();
  });

  it('carries the refused draft to the conversation a new one started, when it got that far', async () => {
    vi.mocked(sendConversationMessage).mockRejectedValue(new Error('refused'));
    const onStarted = vi.fn();
    const reload = vi.fn().mockResolvedValue(undefined);

    Render(input({ onStarted, reload })).setDraft('Hello there');
    await Render(input({ onStarted, reload })).send();

    expect(onStarted).toHaveBeenCalledWith('c1');
    expect(reload).toHaveBeenCalled();
    expect(Render(input({ key: 'c1', openId: 'c1' })).draft).toBe('Hello there');
  });

  it('stops the open conversation and restarts it', async () => {
    const restart = vi.fn();
    await Render(input({ key: 'c1', openId: 'c1', restart })).stop();
    expect(stopConversation).toHaveBeenCalledWith('c1');
    expect(restart).toHaveBeenCalled();
  });

  it('says what stopping refused, and still restarts', async () => {
    vi.mocked(stopConversation).mockRejectedValue(new Error('too late'));
    const restart = vi.fn();
    await Render(input({ key: 'c1', openId: 'c1', restart })).stop();
    expect(Render(input({ key: 'c1', openId: 'c1' })).error).toBe('too late');
    expect(restart).toHaveBeenCalled();
  });

  it('does nothing for a stop with no conversation open', async () => {
    await Render(input()).stop();
    expect(stopConversation).not.toHaveBeenCalled();
  });
});
