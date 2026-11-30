import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { AmbitionLanesBody } from './AmbitionLanes';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionProgress, AmbitionProgressEpic, AmbitionReportRow, Status } from '../types';

/* The open epics under each lane, rendered from props: which rows, which words
   and which classes are checked as text. Where they stand and what colour they
   are is the driver case's. Columns whose names say nothing about order, so a
   rule that read a name would fail. */

const NOW = new Date('2026-11-29T12:00:00Z');

const column = (id: number, name: string, over: Partial<Status> = {}): Status =>
  ({ id, name, sortOrder: id, isTerminal: false, isDeferred: false, isImplementation: false, ...over }) as Status;

const COLUMNS = [
  column(1, 'Zeta'),
  column(2, 'Mu', { isImplementation: true }),
  column(3, 'Beta'),
  column(4, 'Omega', { isTerminal: true }),
];

const epic = (key: string, title: string, over: Partial<AmbitionProgressEpic> = {}): AmbitionProgressEpic => ({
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

const figures = { likely: null, reason: 'too-early', needs: 2 };

const lane = (
  key: string,
  title: string,
  openEpics: AmbitionProgressEpic[] = [],
  startedAt = '2026-10-01T09:00:00Z',
): AmbitionReportRow =>
  ({
    progress: {
      key,
      title,
      startedAt,
      from: '2026-11-16T00:00:00Z',
      now: figures,
      atStart: figures,
      moved: null,
      deliveries: [],
      openEpics,
    } as unknown as AmbitionProgress,
    finishedOn: null,
    capabilities: { total: 9, holds: 7, inFlight: 1, waitsOnPerson: 0, notStarted: 1 },
  }) as AmbitionReportRow;

const EPICS = [
  epic('HA-11', 'Card form', { statusId: 1, statusName: 'Zeta', serves: [4, 1] }),
  epic('HA-12', 'Receipts', { statusId: 2, statusName: 'Mu' }),
  epic('HA-13', 'Refunds', { statusId: 3, statusName: 'Beta', serves: [2] }),
  epic('HA-14', 'Tax rules', { statusId: 2, statusName: 'Mu', waitsOnPerson: true }),
];

const render = (
  rows: AmbitionReportRow[],
  { reader = 'client', phone = false, statuses = COLUMNS }: { reader?: Reader; phone?: boolean; statuses?: Status[] } = {},
) =>
  renderToStaticMarkup(
    <AmbitionLanesBody rows={rows} reader={reader} now={NOW} offsetMinutes={0} phone={phone} statuses={statuses} />,
  );

const count = (html: string, what: string) => html.split(what).length - 1;
const text = (html: string) => html.replace(/<[^>]*>/g, '|').replace(/\|+/g, '|');
const chips = (html: string) =>
  [...html.matchAll(/class="hatch-ambition-chip"><span class="[^"]*"><\/span>([^<]*)</g)].map((m) => m[1]);

const ONE = [lane('HA-2', 'Pay by card', EPICS)];

describe('the open epics under a lane', () => {
  const html = render(ONE);

  it('draws a row for each epic, in the order the read gives them', () => {
    expect(count(html, '<li class="hatch-ambition-lane__epic">')).toBe(4);
    const at = ['Card form', 'Receipts', 'Refunds', 'Tax rules'].map((title) => html.indexOf(`>${title}<`));

    expect(at).toEqual([...at].sort((a, b) => a - b));
    expect(at.every((i) => i > html.indexOf('hatch-ambition-lane__epics'))).toBe(true);
  });

  it('puts them inside the lane, after its track', () => {
    expect(html.indexOf('hatch-ambition-lane__track')).toBeLessThan(html.indexOf('hatch-ambition-lane__epics'));
    expect(count(html, '<li class="hatch-ambition-lane">')).toBe(1);
  });

  it('says the chip for each state to the client', () => {
    expect(chips(html)).toEqual(['Up next', 'Building', 'In review', 'Waiting on a decision']);
  });

  it('says the team’s words: the column’s own name, or that it waits on a person', () => {
    expect(chips(render(ONE, { reader: 'team' }))).toEqual(['Zeta', 'Mu', 'Beta', 'Waiting on a person']);
  });

  it('draws a waiting dot in the waiting colour and the others in the epic violet', () => {
    expect(count(html, 'hatch-ambition-chip__dot hatch-ambition-waiting')).toBe(1);
    expect(count(html, 'hatch-ambition-chip__dot hatch-ambition-lane__epic-dot')).toBe(3);
  });

  it('says which capabilities it serves, and nothing more for the client where it serves none', () => {
    expect(text(html)).toContain('|serves #1, #4|');
    expect(text(html)).toContain('|serves #2|');
    expect(count(html, 'hatch-ambition-lane__serves')).toBe(2);

    const team = render(ONE, { reader: 'team' });
    expect(text(team)).toContain('|serves no capability yet|');
    expect(count(team, 'hatch-ambition-lane__serves')).toBe(4);
  });

  it('puts the key beside the title for the team alone', () => {
    expect(html).not.toContain('Card form<span');
    expect(render(ONE, { reader: 'team' })).toContain('Card form<span class="hatch-ambition-lane__key"> HA-11</span>');
  });

  it('draws a violet bar for each, with the state and the day filed in its tooltip', () => {
    expect(count(html, 'hatch-ambition-lane__epic-bar"')).toBe(4);
    expect(html).toContain('aria-label="Building · filed 12 Nov"');
    expect(html).toContain('aria-label="Up next · filed 12 Nov"');
    expect(render(ONE, { reader: 'team' })).toContain('aria-label="Waiting on a person · filed 12 Nov"');
  });

  it('cuts a bar at the left edge for an epic filed before the axis starts', () => {
    const old = render([lane('HA-2', 'Pay by card', [epic('HA-9', 'Old', { filedOn: '2025-01-05' })])]);

    expect(old).toContain('hatch-ambition-lane__epic-bar hatch-ambition-lane__epic-bar--cut');
    expect(old).toContain('aria-label="Building · filed 5 Jan 2025"');
    expect(html).not.toContain('--cut"');
  });

  it('follows the lane’s sentence with one for each row', () => {
    const spoken = [...html.matchAll(/<p class="hatch-visually-hidden">([^<]*)<\/p>/g)].map((m) => m[1]);

    expect(spoken[0]).toContain('Pay by card. 7 of 9 capabilities delivered.');
    expect(spoken.slice(1)).toEqual([
      'Open epic: Card form. Up next. Serves #1, #4. Filed 12 Nov.',
      'Open epic: Receipts. Building. Filed 12 Nov.',
      'Open epic: Refunds. In review. Serves #2. Filed 12 Nov.',
      'Open epic: Tax rules. Waiting on a decision. Filed 12 Nov.',
    ]);
  });

  it('hides the drawn title and chip from a screen reader, which has the sentence', () => {
    expect(html).toContain('class="hatch-ambition-lane__title hatch-ambition-lane__epic-title" aria-hidden="true"');
    expect(html).toMatch(/hatch-ambition-lane__epic-stand[^>]*aria-hidden="true"/);
  });

  it('names an open epic in the legend, after the run', () => {
    const legend = text(html.slice(html.indexOf('hatch-ambition-lanes__legend')));

    expect(legend).toContain('|The run so far|An open epic|A day capabilities were delivered|');
    expect(html).toContain('hatch-ambition-lanes__mark hatch-ambition-lanes__mark--epic');
  });
});

describe('where there is nothing to draw', () => {
  it('draws nothing for a lane with no open epic, and no legend entry where none has one', () => {
    const none = render([lane('HA-2', 'Pay by card')]);

    expect(none).not.toContain('hatch-ambition-lane__epic');
    expect(none).not.toContain('An open epic');
    expect(none).not.toContain('mark--epic');
  });

  it('draws rows for the lane that has epics and none for one that has not', () => {
    const mixed = render([lane('HA-1', 'Empty'), lane('HA-2', 'Pay by card', EPICS)]);

    expect(count(mixed, 'class="hatch-ambition-lane__epics"')).toBe(1);
    expect(mixed.indexOf('Empty')).toBeLessThan(mixed.indexOf('hatch-ambition-lane__epics'));
  });

  it('draws none on a phone, nor the legend entry', () => {
    const phone = render(ONE, { phone: true });

    expect(phone).not.toContain('hatch-ambition-lane__epic');
    expect(phone).not.toContain('An open epic');
    expect(phone).not.toContain('Open epic:');
  });

  it('draws none until the columns are in hand, and the rest of the lane is as it was', () => {
    const without = render(ONE, { statuses: [] });
    const bare = renderToStaticMarkup(
      <AmbitionLanesBody rows={ONE} reader="client" now={NOW} offsetMinutes={0} phone={false} />,
    );

    expect(without).not.toContain('hatch-ambition-lane__epic');
    expect(without).not.toContain('An open epic');
    expect(without).toContain('hatch-ambition-lane__run');
    expect(without).toBe(bare);
  });
});

describe('the chip near the right edge', () => {
  it('stands beside the bar where a forecast leaves room after today', () => {
    const base = lane('HA-2', 'Pay by card', EPICS);
    const ahead = { likely: { from: '2027-03-01T12:00:00Z', to: '2027-03-05T12:00:00Z', basis: 'both' }, reason: null };
    const forecast = { ...base, progress: { ...base.progress, now: ahead } } as AmbitionReportRow;

    expect(render([forecast])).not.toContain('epic-stand--under');
  });

  it('goes under the bar where nothing is forecast and today is near the end of the axis', () => {
    expect(render(ONE)).toContain('epic-stand--under');
  });

  it('goes under the bar where a long run leaves too little lane after today', () => {
    const long = [lane('HA-2', 'Pay by card', EPICS, '2025-01-05T09:00:00Z')];

    expect(render(long)).toContain('hatch-ambition-lane__epic-stand hatch-ambition-lane__epic-stand--under');
  });
});
