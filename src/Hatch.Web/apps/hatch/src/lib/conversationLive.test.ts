import { describe, expect, it } from 'vitest';
import type { Conversation, ConversationEvent, ConversationReceipt } from '../types';
import { followConversation, mergeEvents, RETRY_MS, WAIT_SECONDS, type Followed, type LiveClient } from './conversationLive';
import { HttpError } from './errors';

const event = (id: number, kind: ConversationEvent['kind'] = 'text'): ConversationEvent => ({
  id,
  turnId: 't',
  kind,
  body: `line ${id}`,
  at: '2026-01-01T12:00:00Z',
});

const receipt = (id: number, over: Partial<ConversationReceipt> = {}): ConversationReceipt => ({
  id,
  turnId: 't',
  verb: 'Filed',
  issueKey: `DEMO-${id}`,
  type: 'task',
  title: `Ticket ${id}`,
  at: '2026-01-01T12:00:00Z',
  ...over,
});

const conversation = (over: Partial<Conversation> = {}): Conversation => ({
  id: 'c1',
  runner: 'Nimbus',
  state: 'running',
  stopRequested: false,
  tokens: 0,
  cost: 0,
  createdAt: '2026-01-01T12:00:00Z',
  updatedAt: '2026-01-01T12:00:00Z',
  events: [],
  title: 'A title',
  runnerState: 'idle',
  runnerClaimKey: null,
  machine: null,
  agent: null,
  unseen: false,
  runnerFacts: null,
  cutOff: false,
  takeover: null,
  hostClaimKey: null,
  hostClaimedAt: null,
  ...over,
});

/** A client that answers from scripts, in order, and records what it was asked. */
function fake(script: {
  whole?: (Conversation | Error)[];
  lines?: (ConversationEvent[] | Error)[];
  rows?: Conversation[][];
  /** One answer per receipts read; an unscripted read answers none. */
  receipts?: (ConversationReceipt[] | Error)[];
}) {
  const asked: string[] = [];
  const next = <T,>(queue: (T | Error)[] | undefined, what: string): Promise<T> => {
    const answer = queue?.shift();
    if (answer === undefined) return Promise.reject(new Error(`nothing scripted for ${what}`));
    return answer instanceof Error ? Promise.reject(answer) : Promise.resolve(answer);
  };
  const client: LiveClient = {
    getConversation: (id) => (asked.push(`get ${id}`), next(script.whole, 'get')),
    getConversationEvents: (_id, after, wait) => (asked.push(`events ${after} ${wait}`), next(script.lines, 'events')),
    getConversations: () => (asked.push('list'), next<Conversation[]>(script.rows, 'list')),
    getConversationReceipts: () => {
      const answer = script.receipts?.shift();
      return answer instanceof Error ? Promise.reject(answer) : Promise.resolve(answer ?? []);
    },
  };
  return { client, asked };
}

async function run(client: LiveClient, initial: Conversation | null = null, signal = new AbortController().signal) {
  const published: Followed[] = [];
  const slept: number[] = [];
  await followConversation({
    id: 'c1',
    client,
    signal,
    initial,
    publish: (next) => published.push(next),
    sleep: (ms) => (slept.push(ms), Promise.resolve()),
  });
  return { published, slept, last: published.at(-1)! };
}

describe('followConversation', () => {
  it('reads an idle conversation once', async () => {
    const { client, asked } = fake({ whole: [conversation({ state: 'idle' })] });
    const { last } = await run(client);

    expect(asked).toEqual(['get c1']);
    expect(last.conversation?.state).toBe('idle');
    expect(last.missing).toBe(false);
  });

  it('follows the lines, asks the state on an empty answer, and reads it whole once idle', async () => {
    const { client, asked } = fake({
      whole: [
        conversation({ events: [event(1, 'user')] }),
        conversation({ state: 'idle', tokens: 40, events: [event(1, 'user'), event(2), event(3)] }),
      ],
      lines: [[event(2)], [], []],
      rows: [[conversation({ stopRequested: true, events: null })], [conversation({ state: 'idle', events: null })]],
    });
    const { published, last } = await run(client);

    expect(asked).toEqual([
      'get c1',
      `events 1 ${WAIT_SECONDS}`,
      `events 2 ${WAIT_SECONDS}`,
      'list',
      `events 2 ${WAIT_SECONDS}`,
      'list',
      'get c1',
    ]);
    // The row carries no lines, so the ones held stay.
    expect(published[2].conversation?.stopRequested).toBe(true);
    expect(published[2].conversation?.events?.map((e) => e.id)).toEqual([1, 2]);
    expect(last.conversation?.tokens).toBe(40);
    expect(last.conversation?.events).toHaveLength(3);
  });

  it('keeps asking after an idle conversation that is taken over, and ends once the takeover has', async () => {
    const asked_ = { state: 'asked', when: 'after', askedAt: '2026-01-01T12:00:00Z', heldAt: null } as const;
    const held = { ...asked_, state: 'held', heldAt: '2026-01-01T12:01:00Z' } as const;
    const { client, asked } = fake({
      whole: [
        conversation({ state: 'idle', takeover: asked_, events: [event(1, 'user')] }),
        conversation({ state: 'idle', takeover: held, events: [event(1, 'user'), event(2, 'takeover')] }),
        conversation({ state: 'idle', events: [event(1, 'user'), event(2, 'takeover'), event(3, 'returned')] }),
      ],
      lines: [[], [event(2, 'takeover')], [], [event(3, 'returned')]],
      rows: [
        [conversation({ state: 'idle', takeover: asked_, hostClaimKey: 'DEMO-19', events: null })],
        [conversation({ state: 'idle', takeover: held, events: null })],
      ],
    });
    const { published, last } = await run(client);

    expect(asked).toEqual([
      'get c1',
      `events 1 ${WAIT_SECONDS}`,
      'list',
      `events 1 ${WAIT_SECONDS}`,
      'get c1',
      `events 2 ${WAIT_SECONDS}`,
      'list',
      `events 2 ${WAIT_SECONDS}`,
      'get c1',
    ]);
    // The row moves the ticket waited on, with no line written.
    expect(published[1].conversation?.hostClaimKey).toBe('DEMO-19');
    expect(last.conversation?.takeover).toBeNull();
    expect(last.conversation?.events).toHaveLength(3);
  });

  it('ends when an ask is withdrawn elsewhere, which writes no line', async () => {
    const takeover = { state: 'asked', when: 'after', askedAt: '2026-01-01T12:00:00Z', heldAt: null } as const;
    const { client, asked } = fake({
      whole: [conversation({ state: 'idle', takeover }), conversation({ state: 'idle' })],
      lines: [[]],
      rows: [[conversation({ state: 'idle', events: null })]],
    });
    const { last } = await run(client);

    expect(asked).toEqual(['get c1', `events 0 ${WAIT_SECONDS}`, 'list', 'get c1']);
    expect(last.conversation?.takeover).toBeNull();
  });

  it('replaces the receipts after the whole read and after each new line, and once more when the turn ends', async () => {
    const { client } = fake({
      whole: [
        conversation({ events: [event(1, 'user')] }),
        conversation({ state: 'idle', events: [event(1, 'user'), event(2)] }),
      ],
      lines: [[event(2)], []],
      rows: [[conversation({ state: 'idle', events: null })]],
      receipts: [[receipt(1)], [receipt(1), receipt(2)], [receipt(2), receipt(3)]],
    });
    const { published } = await run(client);

    // The transcript goes out first each time, with the receipts it had; then the new read replaces them.
    expect(published.map((p) => p.receipts.map((r) => r.id))).toEqual([[], [1], [1], [1, 2], [1, 2], [2, 3]]);
  });

  it('keeps the old receipts, and still publishes the transcript, when the receipts read fails', async () => {
    const { client } = fake({
      whole: [conversation({ events: [event(1, 'user')] }), conversation({ state: 'idle', events: [event(1, 'user'), event(2)] })],
      lines: [[event(2)], []],
      rows: [[conversation({ state: 'idle', events: null })]],
      receipts: [[receipt(1)], new Error('receipts are away'), new Error('still away')],
    });
    const { published, slept, last } = await run(client);

    expect(last.receipts.map((r) => r.id)).toEqual([1]);
    expect(last.error).toBeNull();
    expect(last.conversation?.events).toHaveLength(2);
    // A failed receipts read is no failed read of the transcript: it did not sleep.
    expect(slept).toEqual([]);
    expect(published.some((p) => p.conversation?.events?.length === 2)).toBe(true);
  });

  it('sleeps and retries after a failed read, keeping what it has', async () => {
    const { client } = fake({
      whole: [conversation({ events: [event(1, 'user')] }), conversation({ state: 'idle' })],
      lines: [new Error('the server is away'), []],
      rows: [[conversation({ state: 'idle' })]],
    });
    const { published, slept, last } = await run(client);

    expect(slept).toEqual([RETRY_MS]);
    expect(published[1].error).toBe('the server is away');
    expect(published[1].conversation?.events).toHaveLength(1);
    expect(last.error).toBeNull();
  });

  it('says a 404 is missing and stops', async () => {
    const { client, asked } = fake({ whole: [new HttpError('gone', 404)] });
    const { last } = await run(client, conversation());

    expect(last).toEqual({ id: 'c1', conversation: null, receipts: [], missing: true, error: null });
    expect(asked).toEqual(['get c1']);
  });

  it('publishes nothing once aborted', async () => {
    const abort = new AbortController();
    const client: LiveClient = {
      getConversation: () => {
        abort.abort();
        return Promise.resolve(conversation());
      },
      getConversationEvents: () => Promise.reject(new Error('not asked')),
      getConversations: () => Promise.reject(new Error('not asked')),
      getConversationReceipts: () => Promise.reject(new Error('not asked')),
    };
    const { published } = await run(client, null, abort.signal);
    expect(published).toEqual([]);
  });
});

describe('mergeEvents', () => {
  it('keeps one of each id, oldest first', () => {
    expect(mergeEvents([event(2), event(1)], [event(2), event(3)]).map((e) => e.id)).toEqual([1, 2, 3]);
  });
});
