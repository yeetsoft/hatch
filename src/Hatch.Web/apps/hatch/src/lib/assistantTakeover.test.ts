import { describe, expect, it } from 'vitest';
import type { Conversation, ConversationEvent, ConversationTakeover } from '../types';
import { minutesPhrase, takeoverView, type TakeoverPresses } from './assistantTakeover';
import { turnsOf } from './conversationLines';

const NOW = new Date('2026-03-01T12:00:00Z');

const line = (id: number, kind: ConversationEvent['kind'], turnId = 't'): ConversationEvent => ({
  id,
  turnId,
  kind,
  body: `line ${id}`,
  at: '2026-03-01T11:00:00Z',
});

const conversation = (over: Partial<Conversation> = {}): Conversation => ({
  id: 'c1',
  runner: 'Nimbus',
  state: 'idle',
  stopRequested: false,
  tokens: 0,
  cost: 0,
  createdAt: '2026-03-01T11:00:00Z',
  updatedAt: '2026-03-01T11:00:00Z',
  events: [],
  title: 'A title',
  runnerState: 'working',
  runnerClaimKey: null,
  machine: null,
  agent: null,
  unseen: false,
  runnerFacts: null,
  cutOff: false,
  takeover: null,
  hostClaimKey: 'DEMO-18',
  hostClaimedAt: '2026-03-01T11:46:00Z',
  ...over,
});

const takeover = (over: Partial<ConversationTakeover> = {}): ConversationTakeover => ({
  state: 'asked',
  when: 'after',
  askedAt: '2026-03-01T11:59:00Z',
  heldAt: null,
  ...over,
});

const view = (given: Conversation | null, presses: Partial<TakeoverPresses> = {}) =>
  takeoverView(
    given,
    turnsOf(given?.events ?? [], 'idle'),
    { offering: false, dismissedOffer: null, ...presses },
    NOW,
  );

describe('takeoverView', () => {
  it('draws nothing with no conversation, or with nothing asked for', () => {
    expect(view(null, { offering: true }).kind).toBe('none');
    expect(view(conversation()).kind).toBe('none');
  });

  it('offers on a press, with the ticket and its minutes', () => {
    expect(view(conversation(), { offering: true })).toEqual({ kind: 'offer', key: 'DEMO-18', minutes: 14, when: null });
  });

  it('offers where the last turn asked, until Not now', () => {
    const asked = conversation({ events: [line(1, 'user'), line(2, 'offer')] });
    expect(view(asked).kind).toBe('offer');
    expect(view(asked, { dismissedOffer: 2 }).kind).toBe('none');
    // A press opens it again.
    expect(view(asked, { dismissedOffer: 2, offering: true }).kind).toBe('offer');
  });

  it('forgets an offer once another turn follows, or the machine has been taken since', () => {
    const past = conversation({ events: [line(1, 'user'), line(2, 'offer'), line(3, 'user', 'u')] });
    expect(view(past).kind).toBe('none');
    const spent = conversation({ events: [line(1, 'user'), line(2, 'offer'), line(3, 'returned', 'x')] });
    expect(view(spent).kind).toBe('none');
  });

  it('waits while asked, counting from the claim', () => {
    expect(view(conversation({ takeover: takeover() }), { offering: true })).toEqual({
      kind: 'waiting',
      key: 'DEMO-18',
      minutes: 14,
      when: 'after',
    });
    expect(view(conversation({ takeover: takeover({ when: 'now' }) })).when).toBe('now');
    expect(view(conversation({ takeover: takeover(), hostClaimKey: null, hostClaimedAt: null }))).toMatchObject({
      kind: 'waiting',
      key: null,
      minutes: 0,
    });
  });

  it('is held, counting from when it was taken, then returning', () => {
    const heldAt = '2026-03-01T11:48:00Z';
    expect(view(conversation({ takeover: takeover({ state: 'held', heldAt }) }))).toMatchObject({ kind: 'held', minutes: 12 });
    expect(view(conversation({ takeover: takeover({ state: 'returning', heldAt }) })).kind).toBe('returning');
  });

  it('says one minute and many', () => {
    expect(minutesPhrase(1)).toBe('1 minute');
    expect(minutesPhrase(14)).toBe('14 minutes');
    expect(minutesPhrase(0)).toBe('0 minutes');
  });
});
