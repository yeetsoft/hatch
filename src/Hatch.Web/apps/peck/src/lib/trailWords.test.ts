import { describe, expect, it } from 'vitest';
import type { TodoEvent } from '../keep/types';
import { trailWords } from './trailWords';

const event = (overrides: Partial<TodoEvent> = {}): TodoEvent => ({
  id: 1,
  actor: 'Mary',
  kind: 'created',
  payload: null,
  at: '2026-12-05T09:00:00Z',
  ...overrides,
});

const ZONE = 'UTC';

describe('trailWords', () => {
  it('says who added it', () => {
    expect(trailWords(event(), ZONE)).toBe('Mary added it · 09:00');
  });

  it('names the new title when it renamed', () => {
    expect(trailWords(event({ kind: 'retitled', payload: { from: 'Old', to: 'New' } }), ZONE)).toBe('Mary renamed it to “New” · 09:00');
  });

  it('says what the state became', () => {
    expect(trailWords(event({ kind: 'status_changed', payload: { from: 'Inbox', to: 'Done', fromId: 1, toId: 2, state: 'done' } }), ZONE)).toBe(
      'Mary marked it done · 09:00',
    );
    expect(trailWords(event({ kind: 'status_changed', payload: { to: 'Parked', state: 'dropped' } }), ZONE)).toBe('Mary dropped it · 09:00');
    expect(trailWords(event({ kind: 'status_changed', payload: { to: 'Inbox', state: 'open' } }), ZONE)).toBe('Mary reopened it · 09:00');
  });

  it('names the column instead where an older event carries no state', () => {
    expect(trailWords(event({ kind: 'status_changed', payload: { from: 'Inbox', to: 'Done' } }), ZONE)).toBe('Mary moved it to Done · 09:00');
  });

  it('says whether it was placed or sent back to the inbox', () => {
    expect(trailWords(event({ kind: 'inbox_changed', payload: { from: null, to: '2026-12-05T09:00:00Z' } }), ZONE)).toBe('Mary placed it · 09:00');
    expect(trailWords(event({ kind: 'inbox_changed', payload: { from: '2026-12-01T09:00:00Z', to: null } }), ZONE)).toBe(
      'Mary sent it back to the inbox · 09:00',
    );
  });

  it('says a ticket sent it back to the inbox, with no actor', () => {
    const sent = (reason: string) => event({ actor: 'Hatch', kind: 'inbox_changed', payload: { from: null, to: '2026-12-05T09:00:00Z', reason } });

    expect(trailWords(sent('landed'), ZONE)).toBe('Its ticket landed, so it came back to the inbox · 09:00');
    expect(trailWords(sent('shelved'), ZONE)).toBe('Its ticket was shelved, so it came back to the inbox · 09:00');
  });

  it('names the due date set, or says it was cleared', () => {
    expect(trailWords(event({ kind: 'due_changed', payload: { from: null, to: '2026-12-24' } }), ZONE)).toBe(
      'Mary set the due date to 24 Dec 2026 · 09:00',
    );
    expect(trailWords(event({ kind: 'due_changed', payload: { from: '2026-12-24', to: null } }), ZONE)).toBe('Mary cleared the due date · 09:00');
  });

  it('says the ticket mark was set or cleared', () => {
    expect(trailWords(event({ kind: 'needs_ticket_changed', payload: { from: false, to: true } }), ZONE)).toBe(
      'Mary marked it as needing a ticket · 09:00',
    );
    expect(trailWords(event({ kind: 'needs_ticket_changed', payload: { from: true, to: false } }), ZONE)).toBe(
      'Mary cleared the ticket mark · 09:00',
    );
  });

  it('says it was left out of the client’s report, or put back', () => {
    expect(trailWords(event({ kind: 'left_out_of_report_changed', payload: { from: false, to: true } }), ZONE)).toBe(
      "Mary left it out of the client's report · 09:00",
    );
    expect(trailWords(event({ kind: 'left_out_of_report_changed', payload: { from: true, to: false } }), ZONE)).toBe(
      "Mary put it back in the client's report · 09:00",
    );
  });

  it('names who asked, or says it was cleared', () => {
    expect(trailWords(event({ kind: 'asked_by_changed', payload: { from: null, to: { name: 'Theo', personId: null } } }), ZONE)).toBe(
      'Mary said Theo asked · 09:00',
    );
    expect(trailWords(event({ kind: 'asked_by_changed', payload: { from: { name: 'Theo' }, to: null } }), ZONE)).toBe(
      'Mary cleared who asked · 09:00',
    );
  });

  it('says where it came from changed, or was cleared', () => {
    expect(trailWords(event({ kind: 'source_changed', payload: { from: null, to: { kind: 'slack' } } }), ZONE)).toBe(
      'Mary changed where it came from · 09:00',
    );
    expect(trailWords(event({ kind: 'source_changed', payload: { from: { kind: 'slack' }, to: null } }), ZONE)).toBe(
      'Mary cleared where it came from · 09:00',
    );
  });

  it('says who it was given to, or taken off, or that nobody has it', () => {
    expect(trailWords(event({ kind: 'assignee_changed', payload: { from: null, to: { name: 'Theo' } } }), ZONE)).toBe(
      'Mary gave it to Theo · 09:00',
    );
    expect(trailWords(event({ kind: 'assignee_changed', payload: { from: { name: 'Theo' }, to: null } }), ZONE)).toBe(
      'Mary took it off Theo · 09:00',
    );
  });

  it('names the todo it was split into, and the one it was split off', () => {
    expect(trailWords(event({ kind: 'split', payload: { into: 'TODO-8' } }), ZONE)).toBe('Mary split it in two, making TODO-8 · 09:00');
    expect(trailWords(event({ kind: 'split', payload: { from: 'TODO-7' } }), ZONE)).toBe('Mary split it off TODO-7 · 09:00');
    expect(trailWords(event({ kind: 'split', payload: {} }), ZONE)).toBe('Mary split it · 09:00');
  });

  it('reads an unknown kind as a plain change', () => {
    expect(trailWords(event({ kind: 'something_odd', payload: {} }), ZONE)).toBe('Mary changed something · 09:00');
  });

  it('gives both times where an event arrived later than it happened', () => {
    expect(trailWords(event({ at: '2026-12-01T09:00:00Z', arrivedAt: '2026-12-05T09:30:00Z' }), ZONE)).toBe(
      'Mary added it · 09:00 · arrived 09:30',
    );
  });

  it('gives one time where the two agree', () => {
    expect(trailWords(event({ arrivedAt: '2026-12-05T09:00:30Z' }), ZONE)).toBe('Mary added it · 09:00');
  });
});

describe('trailWords, a draft', () => {
  it('says who wrote it', () => {
    expect(trailWords(event({ actor: 'mary-agent', kind: 'drafted' }), ZONE)).toBe('mary-agent wrote a draft · 09:00');
  });

  it('says who said it was sent, and when', () => {
    expect(trailWords(event({ actor: 'Mary', kind: 'draft_sent', payload: { commentId: 4 } }), ZONE)).toBe('Mary said the draft was sent · 09:00');
  });
});
