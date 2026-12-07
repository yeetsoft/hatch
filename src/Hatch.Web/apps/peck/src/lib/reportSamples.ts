/** Reports the tests read. Only tests import this: nothing in the built page does. */
import type { ListReport } from '../keep/report';

/** The week of 30 November 2026, read after it ended, with something in every part. */
export const sampleReport = (): ListReport => ({
  from: '2026-11-30T00:00:00+00:00',
  to: '2026-12-07T00:00:00+00:00',
  readAt: '2026-12-07T12:00:00+00:00',
  totals: { cameIn: 4, done: 2, dropped: 1, openAtStart: 5, openAtEnd: 6, medianSecondsToDone: 7500 },
  days: [
    { day: '2026-11-30', cameIn: 3, done: 0, dropped: 0 },
    { day: '2026-12-01', cameIn: 1, done: 2, dropped: 1 },
  ],
  askedBy: [
    { name: 'Theo', personId: null, cameIn: 2, done: 1, dropped: 1 },
    { name: 'Mary', personId: 'p1', cameIn: 1, done: 1, dropped: 0 },
    { name: null, personId: null, cameIn: 1, done: 0, dropped: 0 },
  ],
  sources: { meeting: 2, slack: 1, email: 0, other: 0, none: 1 },
  wentOut: [
    { key: 'PECK-4', title: 'Print the notice', askedBy: { name: 'Theo', personId: null }, state: 'done', at: '2026-12-01T09:00:00+00:00' },
    { key: 'PECK-5', title: 'Paint the door', askedBy: { name: 'Mary', personId: 'p1' }, state: 'done', at: '2026-12-01T10:00:00+00:00' },
    { key: 'PECK-6', title: 'Hire a van', askedBy: { name: 'Theo', personId: null }, state: 'dropped', at: '2026-12-01T11:00:00+00:00' },
  ],
  oldestOpen: [
    { key: 'PECK-1', title: 'Book the hall', askedBy: { name: 'Mary', personId: 'p1' }, madeAt: '2026-12-02T00:00:00+00:00', timesAsked: 3 },
    { key: 'PECK-2', title: 'Mend the gate', askedBy: null, madeAt: '2026-12-05T00:00:00+00:00', timesAsked: 1 },
  ],
  time: {
    countedSeconds: 5400,
    people: [
      { personId: 'p1', name: 'Mary', countedSeconds: 4200 },
      { personId: 'p2', name: 'Sam', countedSeconds: 1200 },
    ],
    todos: [{ key: 'PECK-3', title: 'Price the paint', askedBy: { name: 'Theo', personId: null }, countedSeconds: 5400 }],
  },
  sent: [
    { key: 'HA-1', title: 'A first ticket', landed: true },
    { key: 'HA-2', title: 'A second ticket', landed: false },
  ],
  shipped: [
    { key: 'HA-1', title: 'A first ticket' },
    { key: '', title: '' },
  ],
  shelved: 1,
  cameBack: 1,
  askedAgain: 2,
  repeatAsks: 3,
  leftOut: { todos: 3, countedSeconds: 7800 },
});

/** A period nothing happened in. */
export const emptyReport = (): ListReport => ({
  from: '2026-11-30T00:00:00+00:00',
  to: '2026-12-07T00:00:00+00:00',
  readAt: '2026-12-07T12:00:00+00:00',
  totals: { cameIn: 0, done: 0, dropped: 0, openAtStart: 0, openAtEnd: 0, medianSecondsToDone: null },
  days: [{ day: '2026-11-30', cameIn: 0, done: 0, dropped: 0 }],
  askedBy: [],
  sources: { meeting: 0, slack: 0, email: 0, other: 0, none: 0 },
  wentOut: [],
  oldestOpen: [],
  time: { countedSeconds: 0, people: [], todos: [] },
  sent: [],
  shipped: [],
  shelved: 0,
  cameBack: 0,
  askedAgain: 0,
  repeatAsks: 0,
  leftOut: { todos: 0, countedSeconds: 0 },
});
