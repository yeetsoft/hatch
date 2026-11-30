import { describe, expect, it } from 'vitest';
import { hasLanded, landedGroups, landedHeader, shippedGroups, storyGroups } from './reportLanded';
import type { Reader } from './reportSettings';
import type { AmbitionProgress, AmbitionProgressEpic, AmbitionReportRow, Status } from '../types';

const NOW = new Date('2026-11-29T12:00:00Z');

const column = (id: number, name: string, over: Partial<Status> = {}): Status =>
  ({ id, name, sortOrder: id, isTerminal: false, isDeferred: false, isImplementation: false, ...over }) as Status;

const COLUMNS = [
  column(1, 'Zeta'),
  column(2, 'Mu', { isImplementation: true }),
  column(3, 'Beta'),
  column(4, 'Omega', { isTerminal: true }),
];

type Shipped = AmbitionProgress['period']['epics'][number];
type Story = AmbitionProgress['period']['stories'][number];

const shipped = (key: string, title: string, over: Partial<Shipped> = {}): Shipped => ({
  key,
  title,
  closedAt: '2026-11-20T12:00:00Z',
  releaseNote: null,
  serves: [],
  servesHolding: [],
  ...over,
});

const story = (key: string, title: string, epicKey: string, closedAt = '2026-11-19T12:00:00Z'): Story => ({
  key,
  title,
  closedAt,
  epicKey,
  releaseNote: null,
});

const open = (key: string, title: string, over: Partial<AmbitionProgressEpic> = {}): AmbitionProgressEpic => ({
  key,
  title,
  filedOn: '2026-11-12',
  statusId: 2,
  statusName: 'Mu',
  waitsOnPerson: false,
  why: null,
  serves: [],
  ...over,
});

const capability = (position: number, statement: string, state = 'delivered') => ({ position, statement, state });

const row = (
  key: string,
  title: string,
  {
    epics = [],
    stories = [],
    openEpics = [],
    capabilities = [],
  }: {
    epics?: Shipped[];
    stories?: Story[];
    openEpics?: AmbitionProgressEpic[];
    capabilities?: ReturnType<typeof capability>[];
  } = {},
): AmbitionReportRow =>
  ({
    progress: { key, title, period: { delivered: [], epics, stories }, openEpics, capabilities },
  }) as unknown as AmbitionReportRow;

const draw = (rows: AmbitionReportRow[], reader: Reader = 'client', offsetMinutes = 0, statuses = COLUMNS) =>
  landedGroups(rows, reader, NOW, offsetMinutes, statuses);

describe('a group’s header', () => {
  it('counts one and many', () => {
    expect(landedHeader(1, 4)).toBe('1 epic shipped, 4 stories landed');
    expect(landedHeader(2, 1)).toBe('2 epics shipped, 1 story landed');
  });

  it('leaves out a part that counts none', () => {
    expect(landedHeader(3, 0)).toBe('3 epics shipped');
    expect(landedHeader(0, 1)).toBe('1 story landed');
    expect(landedHeader(0, 0)).toBe('');
  });

  it('counts the stories drawn, under shipped and open epics alike', () => {
    const [group] = draw([
      row('HA-1', 'Pay', {
        epics: [shipped('HA-10', 'Cards')],
        openEpics: [open('HA-20', 'Refunds')],
        stories: [story('HA-11', 'a', 'HA-10'), story('HA-21', 'b', 'HA-20'), story('HA-31', 'unlisted', 'HA-30')],
      }),
    ]);

    expect(group.header).toBe('1 epic shipped, 2 stories landed');
  });
});

describe('the two parts the print view draws', () => {
  const groups = draw([
    row('HA-1', 'Pay', {
      epics: [shipped('HA-10', 'Cards', { releaseNote: 'Pay by card.' })],
      openEpics: [open('HA-20', 'Refunds')],
      stories: [
        story('HA-21', 'under the open one', 'HA-20', '2026-11-21T12:00:00Z'),
        story('HA-11', 'under the shipped one', 'HA-10', '2026-11-19T12:00:00Z'),
        story('HA-12', 'the newest', 'HA-10', '2026-11-22T12:00:00Z'),
      ],
    }),
    row('HA-2', 'Open only', { openEpics: [open('HA-30', 'Stock')], stories: [story('HA-31', 'c', 'HA-30')] }),
    row('HA-3', 'Shipped only', { epics: [shipped('HA-40', 'Bare')] }),
  ]);

  it('gives the shipped part the groups that shipped, with no story and no open epic', () => {
    const drawn = shippedGroups(groups);

    expect(drawn.map((g) => g.title)).toEqual(['Pay', 'Shipped only']);
    expect(drawn[0].shipped.map((e) => [e.title, e.note, e.stories])).toEqual([['Cards', 'Pay by card.', []]]);
    expect(drawn[0].open).toEqual([]);
    expect(drawn[0].header).toBe('1 epic shipped, 3 stories landed');
  });

  it('gives the story part every story of a group in one list, newest first', () => {
    const drawn = storyGroups(groups);

    expect(drawn.map((g) => [g.title, g.stories.map((s) => s.title)])).toEqual([
      ['Pay', ['the newest', 'under the open one', 'under the shipped one']],
      ['Open only', ['c']],
    ]);
    expect(drawn[0].header).toBe('1 epic shipped, 3 stories landed');
  });

  it('changes nothing in the groups it was given', () => {
    shippedGroups(groups);
    storyGroups(groups);

    expect(groups[0].shipped[0].stories.map((s) => s.title)).toEqual(['under the shipped one', 'the newest']);
  });
});

describe('which groups there are', () => {
  it('keeps the report’s order, and has none for an ambition with nothing landed', () => {
    const groups = draw([
      row('HA-3', 'Third', { epics: [shipped('HA-30', 'c')] }),
      row('HA-2', 'Nothing', { openEpics: [open('HA-20', 'Quiet')] }),
      row('HA-1', 'First', { epics: [shipped('HA-10', 'a')] }),
    ]);

    expect(groups.map((g) => g.title)).toEqual(['Third', 'First']);
  });

  it('keeps the read’s order of shipped epics and of stories', () => {
    const [group] = draw([
      row('HA-1', 'Pay', {
        epics: [shipped('HA-12', 'Newer'), shipped('HA-11', 'Older')],
        stories: [story('HA-15', 'Later', 'HA-12'), story('HA-13', 'Other', 'HA-11'), story('HA-14', 'Earlier', 'HA-12')],
      }),
    ]);

    expect(group.shipped.map((e) => e.title)).toEqual(['Newer', 'Older']);
    expect(group.shipped[0].stories.map((s) => s.title)).toEqual(['Later', 'Earlier']);
    expect(group.shipped[1].stories.map((s) => s.title)).toEqual(['Other']);
  });

  it('draws an open epic with a landed story, in board order, and none without one', () => {
    const [group] = draw([
      row('HA-1', 'Pay', {
        openEpics: [open('HA-30', 'First'), open('HA-20', 'Quiet'), open('HA-10', 'Last')],
        stories: [story('HA-11', 'a', 'HA-10'), story('HA-31', 'b', 'HA-30')],
      }),
    ]);

    expect(group.open.map((e) => e.title)).toEqual(['First', 'Last']);
    expect(group.header).toBe('2 stories landed');
  });

  it('draws no open epic until the columns are in hand, and still knows something landed', () => {
    const rows = [
      row('HA-1', 'Pay', { openEpics: [open('HA-10', 'Refunds')], stories: [story('HA-11', 'a', 'HA-10')] }),
    ];

    expect(draw(rows, 'client', 0, [])).toEqual([]);
    expect(hasLanded(rows)).toBe(true);
  });

  it('says nothing landed where no epic shipped and no story is under an open one', () => {
    const rows = [row('HA-1', 'Pay', { openEpics: [open('HA-10', 'Refunds')] })];

    expect(draw(rows)).toEqual([]);
    expect(hasLanded(rows)).toBe(false);
  });
});

describe('a shipped epic', () => {
  it('words its day as the chart does, in the reader’s own time zone', () => {
    const rows = [
      row('HA-1', 'Pay', {
        epics: [shipped('HA-10', 'Cards', { closedAt: '2026-11-20T23:30:00Z' })],
        stories: [story('HA-11', 'a', 'HA-10', '2026-11-20T00:30:00Z')],
      }),
    ];
    const [east] = draw(rows, 'client', 60);
    const [west] = draw(rows, 'client', -60);

    expect([east.shipped[0].day, east.shipped[0].words]).toEqual(['2026-11-21', '21 Nov']);
    expect([west.shipped[0].day, west.shipped[0].words]).toEqual(['2026-11-20', '20 Nov']);
    expect(west.shipped[0].stories[0].words).toBe('19 Nov');
  });

  it('adds the year where it is not this one', () => {
    const [group] = draw([row('HA-1', 'Pay', { epics: [shipped('HA-10', 'Cards', { closedAt: '2025-12-31T12:00:00Z' })] })]);

    expect(group.shipped[0].words).toBe('31 Dec 2025');
  });

  it('trims its release note, and has none for a blank one', () => {
    const [group] = draw([
      row('HA-1', 'Pay', {
        epics: [
          shipped('HA-10', 'Noted', { releaseNote: '\n  Pay by card.  \n' }),
          shipped('HA-11', 'Blank', { releaseNote: '  \n ' }),
          shipped('HA-12', 'Bare'),
        ],
      }),
    ]);

    expect(group.shipped.map((e) => e.note)).toEqual(['Pay by card.', null, null]);
  });

  it('badges the capabilities it serves that hold now, by number', () => {
    const [group] = draw([
      row('HA-1', 'Pay', {
        epics: [shipped('HA-10', 'Cards', { serves: [3, 2, 1], servesHolding: [3, 1] })],
        capabilities: [capability(1, 'One'), capability(2, 'Two', 'in-progress'), capability(3, 'Three')],
      }),
    ]);

    expect(group.shipped[0].badges.map((b) => b.position)).toEqual([1, 3]);
    expect(group.shipped[0].badges[0].name).toBe('Capability 1: One, Delivered');
  });

  it('badges none where it serves none that holds', () => {
    const [group] = draw([row('HA-1', 'Pay', { epics: [shipped('HA-10', 'Cards', { serves: [2] })] })]);

    expect(group.shipped[0].badges).toEqual([]);
  });
});

describe('an open epic’s badges and chip', () => {
  const rows = [
    row('HA-1', 'Pay', {
      openEpics: [open('HA-10', 'Refunds', { statusId: 3, statusName: 'Beta', serves: [9, 3, 2, 1] })],
      stories: [story('HA-11', 'a', 'HA-10')],
      capabilities: [capability(1, 'One'), capability(2, 'Two', 'in-progress'), capability(3, 'Three', 'waiting')],
    }),
  ];

  it('numbers every capability it serves, held or not, and says each one’s state', () => {
    const [group] = draw(rows);

    expect(group.open[0].badges.map((b) => [b.position, b.statement, b.state])).toEqual([
      [1, 'One', 'Delivered'],
      [2, 'Two', 'In progress'],
      [3, 'Three', 'In progress'],
      [9, null, null],
    ]);
    expect(group.open[0].badges[3].name).toBe('Capability 9');
  });

  it('says the team’s words for the state', () => {
    const [group] = draw(rows, 'team');

    expect(group.open[0].badges.map((b) => b.state)).toEqual(['holds', 'in flight', 'in flight', null]);
  });

  it('takes the chart’s own chip', () => {
    expect([draw(rows)[0].open[0].stand, draw(rows)[0].open[0].chip]).toEqual(['review', 'In review']);
    expect(draw(rows, 'team')[0].open[0].chip).toBe('Beta');
  });
});

describe('keys', () => {
  const rows = [
    row('HA-1', 'Pay', {
      epics: [shipped('HA-10', 'Cards')],
      openEpics: [open('HA-20', 'Refunds')],
      stories: [story('HA-11', 'a', 'HA-10'), story('HA-21', 'b', 'HA-20')],
    }),
  ];
  const keys = (reader: Reader) => {
    const [group] = draw(rows, reader);
    const epics = [...group.shipped, ...group.open];

    return [group.key, ...epics.flatMap((e) => [e.key, ...e.stories.map((s) => s.key)])];
  };

  it('are the team’s alone', () => {
    expect(keys('client')).toEqual([null, null, null, null, null]);
    expect(keys('team')).toEqual(['HA-1', 'HA-10', 'HA-11', 'HA-20', 'HA-21']);
  });
});
