import { describe, expect, it } from 'vitest';
import {
  capabilityDots,
  countLine,
  lastFact,
  likelyDone,
  nowChip,
  reasonLine,
  sinceStart,
  startedWords,
  stateWords,
  writtenName,
} from './ambitionCards';
import type {
  AmbitionCapabilityCounts,
  AmbitionProgress,
  AmbitionProgressCapability,
  AmbitionProgressEpic,
  AmbitionReportRow,
  CapabilityState,
  Status,
} from '../types';

/* A card's words, apart from the component that places them. */

const NOW = new Date('2026-11-29T12:00:00Z');

const capability = (
  position: number,
  state: CapabilityState,
  statement: string,
  shortName = statement,
): AmbitionProgressCapability => ({
  id: position + 100,
  position,
  shortName,
  stage: 'planned',
  waitsOnPerson: state === 'waiting',
  epicKeys: [],
  statement,
  state,
}) as AmbitionProgressCapability;

const counts = (over: Partial<AmbitionCapabilityCounts> = {}): AmbitionCapabilityCounts => ({
  total: 9,
  holds: 7,
  inFlight: 1,
  waitsOnPerson: 1,
  notStarted: 0,
  ...over,
});

const range = { from: '2026-12-25T12:00:00Z', to: '2026-12-30T12:00:00Z', basis: 'both' as const };

const row = (
  progress: Partial<AmbitionProgress> = {},
  over: Partial<AmbitionReportRow> = {},
): AmbitionReportRow =>
  ({
    progress: {
      key: 'HA-1',
      title: 'Pay by card',
      startedAt: '2026-11-03T09:00:00Z',
      now: { likely: range, reason: null, needs: null },
      period: { delivered: [] },
      openEpics: [],
      capabilities: [],
      summary: '',
      ...progress,
    } as unknown as AmbitionProgress,
    finishedOn: null,
    capabilities: counts(),
    budget: { budgetUsd: 30, spentUsd: 12.5, unpricedSessions: 0, spent: false },
    reason: null,
    ...over,
  }) as AmbitionReportRow;

describe('a dot’s state in words', () => {
  it('uses the client’s four', () => {
    expect(stateWords('delivered', 'client')).toBe('Delivered');
    expect(stateWords('in-progress', 'client')).toBe('In progress');
    expect(stateWords('waiting', 'client')).toBe('Waiting on a decision');
    expect(stateWords('not-started', 'client')).toBe('Not started');
  });

  it('uses the board’s four for the team', () => {
    expect(stateWords('delivered', 'team')).toBe('Holds');
    expect(stateWords('in-progress', 'team')).toBe('In flight');
    expect(stateWords('waiting', 'team')).toBe('Waiting on a person');
    expect(stateWords('not-started', 'team')).toBe('Not started');
  });
});

describe('a written name', () => {
  it('is the name where one was written', () => {
    expect(writtenName({ shortName: 'Card form', statement: 'A donor can pay by card' })).toBe('Card form');
  });

  it('is null where the read stood the statement in for it', () => {
    expect(writtenName({ shortName: 'A donor can pay', statement: 'A donor can pay' })).toBeNull();
    expect(writtenName({ shortName: '  ', statement: 'A donor can pay' })).toBeNull();
  });

  it('is null where it is the statement cut short with an ellipsis', () => {
    expect(writtenName({ shortName: 'A donor can pay by…', statement: 'A donor can pay by card or by cheque' })).toBeNull();
  });
});

describe('the dots', () => {
  const capabilities = [
    capability(2, 'in-progress', 'Receipts are sent.'),
    capability(1, 'delivered', 'A donor can pay by card', 'Card form'),
    capability(3, 'waiting', 'Refunds are possible'),
    capability(4, 'not-started', 'Tax rules apply'),
  ];

  it('stands one for each capability in position order, the number inside it', () => {
    const dots = capabilityDots(row({ capabilities }), 'client');

    expect(dots.map((d) => d.number)).toEqual([1, 2, 3, 4]);
  });

  it('takes each state’s class from the capability bar', () => {
    const dots = capabilityDots(row({ capabilities }), 'client');

    expect(dots.map((d) => d.tone)).toEqual(['holds', 'in-flight', 'waiting', 'not-started']);
  });

  it('says the same words in the label as in the tooltip, leading with a written name', () => {
    const [named, plain] = capabilityDots(row({ capabilities }), 'client');

    expect(named.label).toBe('Capability 1. Card form. A donor can pay by card. Delivered.');
    expect(named.heading).toBe('Card form');
    expect(named.body).toEqual(['A donor can pay by card', 'Delivered']);

    expect(plain.label).toBe('Capability 2. Receipts are sent. In progress.');
    expect(plain.heading).toBe('Receipts are sent.');
    expect(plain.body).toEqual(['In progress']);
  });

  it('says the board’s words to the team', () => {
    const dots = capabilityDots(row({ capabilities }), 'team');

    expect(dots.map((d) => d.stateWords)).toEqual(['Holds', 'In flight', 'Waiting on a person', 'Not started']);
    expect(dots[2].label).toBe('Capability 3. Refunds are possible. Waiting on a person.');
  });

  it('draws none for an ambition with no capability', () => {
    expect(capabilityDots(row(), 'client')).toEqual([]);
  });
});

describe('the count line', () => {
  it('names each state that counts, in the client’s words', () => {
    expect(countLine(counts(), 'client')).toBe('7 of 9: 7 delivered · 1 in progress · 1 waiting on a decision');
  });

  it('leaves out a state at zero', () => {
    expect(countLine(counts({ total: 8, inFlight: 0, waitsOnPerson: 0, notStarted: 1 }), 'client')).toBe(
      '7 of 8: 7 delivered · 1 not started',
    );
  });

  it('says the board’s words to the team, and agrees with the number', () => {
    expect(countLine(counts(), 'team')).toBe('7 of 9: 7 hold · 1 in flight · 1 waiting on a person');
    expect(countLine(counts({ total: 3, holds: 1, inFlight: 2, waitsOnPerson: 0 }), 'team')).toBe(
      '1 of 3: 1 holds · 2 in flight',
    );
  });

  it('leaves out delivered where none is', () => {
    expect(countLine(counts({ total: 2, holds: 0, inFlight: 0, waitsOnPerson: 0, notStarted: 2 }), 'client')).toBe(
      '0 of 2: 2 not started',
    );
  });

  it('says so where there is no capability', () => {
    expect(countLine(counts({ total: 0, holds: 0, inFlight: 0, waitsOnPerson: 0 }), 'client')).toBe(
      'No capabilities yet',
    );
  });
});

describe('likely done', () => {
  it('is the range as the lanes word it', () => {
    expect(likelyDone(row(), NOW, 0)).toBe('25 – 30 Dec');
  });

  it('is too early to say where there is no range', () => {
    expect(likelyDone(row({ now: { likely: null, reason: 'too-early', needs: 2 } as AmbitionProgress['now'] }), NOW, 0)).toBe(
      'Too early to say',
    );
    expect(likelyDone(row({ now: { likely: null, reason: 'no-pace', needs: null } as AmbitionProgress['now'] }), NOW, 0)).toBe(
      'Too early to say',
    );
  });

  it('is Complete where every capability is delivered', () => {
    expect(likelyDone(row({ now: { likely: null, reason: 'complete', needs: null } as AmbitionProgress['now'] }), NOW, 0)).toBe(
      'Complete',
    );
  });

  it('is the day it finished for one that has', () => {
    expect(likelyDone(row({}, { finishedOn: '2026-11-20' }), NOW, 0)).toBe('Finished 20 Nov');
  });
});

describe('since the period’s start', () => {
  const delivered = (n: number) => ({
    period: { delivered: Array.from({ length: n }, (_, i) => ({ id: i, position: i + 1, statement: 's', day: '2026-11-20' })) },
  });

  it('counts what was delivered in the period', () => {
    expect(sinceStart(row(delivered(3) as Partial<AmbitionProgress>), 'client')).toBe('+3 delivered');
    expect(sinceStart(row(delivered(3) as Partial<AmbitionProgress>), 'team')).toBe('+3 hold');
    expect(sinceStart(row(delivered(1) as Partial<AmbitionProgress>), 'team')).toBe('+1 holds');
  });

  it('says no change where none was', () => {
    expect(sinceStart(row(delivered(0) as Partial<AmbitionProgress>), 'client')).toBe('No change');
  });
});

describe('the last fact', () => {
  it('is Started with the day for a client', () => {
    expect(lastFact(row(), 'client', NOW, 0)).toEqual({ label: 'Started', words: '3 Nov' });
  });

  it('says none is recorded where there is no start', () => {
    expect(startedWords(row({ startedAt: null }), NOW, 0)).toBe('Not recorded');
  });

  it('is Spent against the budget for the team', () => {
    expect(lastFact(row(), 'team', NOW, 0)).toEqual({ label: 'Spent', words: '$12.50 of $30.00' });
  });
});

describe('the reason line', () => {
  it('is the read’s reason as one sentence', () => {
    expect(reasonLine(row({}, { reason: '2 capabilities were added on 8 January' }))).toBe(
      '2 capabilities were added on 8 January.',
    );
  });

  it('is null where the scope did not move', () => {
    expect(reasonLine(row())).toBeNull();
  });
});

describe('an open epic’s chip', () => {
  const column = (id: number, name: string, over: Partial<Status> = {}): Status =>
    ({ id, name, sortOrder: id, isTerminal: false, isDeferred: false, isImplementation: false, ...over }) as Status;
  const columns = [column(1, 'Zeta'), column(2, 'Mu', { isImplementation: true }), column(3, 'Beta')];
  const epic = (over: Partial<AmbitionProgressEpic> = {}): AmbitionProgressEpic => ({
    key: 'HA-11',
    title: 'Card form',
    filedOn: '2026-11-12',
    statusId: 2,
    statusName: 'Mu',
    waitsOnPerson: false,
    why: null,
    serves: [],
    ...over,
  });

  it('is the chart’s own words', () => {
    expect(nowChip(epic(), columns, 'client')).toEqual({ words: 'Building', waiting: false });
    expect(nowChip(epic({ statusId: 3, statusName: 'Beta' }), columns, 'client')?.words).toBe('In review');
    expect(nowChip(epic({ statusId: 1, statusName: 'Zeta' }), columns, 'client')?.words).toBe('Up next');
    expect(nowChip(epic({ waitsOnPerson: true }), columns, 'client')).toEqual({
      words: 'Waiting on a decision',
      waiting: true,
    });
  });

  it('is the column’s own name for the team', () => {
    expect(nowChip(epic(), columns, 'team')?.words).toBe('Mu');
    expect(nowChip(epic({ waitsOnPerson: true }), columns, 'team')?.words).toBe('Waiting on a person');
  });

  it('is left out for a client without the columns, rather than wrong', () => {
    expect(nowChip(epic(), [], 'client')).toBeNull();
    expect(nowChip(epic({ waitsOnPerson: true }), [], 'client')?.words).toBe('Waiting on a decision');
    expect(nowChip(epic(), [], 'team')?.words).toBe('Mu');
  });
});
