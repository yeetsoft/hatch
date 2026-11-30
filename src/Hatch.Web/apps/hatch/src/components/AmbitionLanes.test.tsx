import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { AmbitionLanes, AmbitionLanesBody, TipCapability } from './AmbitionLanes';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionProgress, AmbitionReport, AmbitionReportRow } from '../types';

/* No DOM runner: the lanes are rendered from props, so what each lane says and
   which marks it holds are checked as text. Where they stand, the colours and
   the tooltips are the driver case's. */

const NOW = new Date('2026-11-29T12:00:00Z');

/** The figures at an instant: a range between two days, or why there is none. */
const figures = (
  days: [string, string] | null = null,
  reason: string | null = days ? null : 'too-early',
): AmbitionProgress['now'] =>
  ({
    likely: days && { from: `${days[0]}T12:00:00Z`, to: `${days[1]}T12:00:00Z`, basis: 'both' },
    reason,
    needs: reason === 'too-early' ? 2 : null,
  }) as AmbitionProgress['now'];

const row = (key: string, title: string, over: Partial<AmbitionReportRow> = {}, days: string[] = []): AmbitionReportRow =>
  ({
    progress: {
      key,
      title,
      startedAt: '2026-10-01T09:00:00Z',
      from: '2026-11-16T00:00:00Z',
      now: figures(),
      atStart: figures(),
      moved: null,
      openEpics: [],
      deliveries: days.map((day, i) => ({
        day,
        count: 1,
        capabilities: [{ id: i + 1, position: i + 1, statement: `Statement ${i + 1}`, name: null }],
        landed: [],
      })),
    } as unknown as AmbitionProgress,
    finishedOn: null,
    capabilities: { total: 9, holds: 7, inFlight: 1, waitsOnPerson: 0, notStarted: 1 },
    ...over,
  }) as AmbitionReportRow;

const ROWS = [
  row('HA-2', 'Pay by card', {}, ['2026-10-10', '2026-11-10']),
  row('HA-1', 'Order by phone', { finishedOn: '2026-11-20' }, ['2026-11-20']),
];

const lanes = (reader: Reader = 'client', phone = false, rows = ROWS) =>
  renderToStaticMarkup(
    <AmbitionLanesBody rows={rows} reader={reader} now={NOW} offsetMinutes={0} phone={phone} />,
  );

const text = (html: string) => html.replace(/<[^>]*>/g, '|').replace(/\|+/g, '|');
const count = (html: string, what: string) => html.split(what).length - 1;

describe('a capability in a dot’s tooltip', () => {
  const item = (name: string | null) =>
    renderToStaticMarkup(<TipCapability name={name} statement="Partners can place an order" />);

  it('leads with its written name, then its statement', () => {
    expect(item('Orders')).toBe(
      '<li><span class="hatch-ambition-lanes__tip-name">Orders</span> Partners can place an order</li>',
    );
  });

  it('is the bare statement where no name was written', () => {
    expect(item(null)).toBe('<li>Partners can place an order</li>');
  });
});

describe('the section', () => {
  const html = lanes();

  it('is named by its heading', () => {
    const id = /<section class="hatch-ambition-lanes" aria-labelledby="([^"]+)"/.exec(html)?.[1];

    expect(html).toContain(`<h3 class="hatch-ambition-lanes__heading" id="${id}">Where each ambition stands</h3>`);
  });

  it('draws a lane for each ambition, in the read’s order', () => {
    expect(count(html, '<li class="hatch-ambition-lane">')).toBe(2);
    expect(html.indexOf('Pay by card')).toBeLessThan(html.indexOf('Order by phone'));
  });

  it('draws one axis and one line for today on a desk', () => {
    expect(count(html, 'class="hatch-ambition-lanes__axis"')).toBe(1);
    expect(count(html, 'class="hatch-ambition-lanes__today"')).toBe(1);
    expect(count(html, '>Today</span>')).toBe(1);
  });

  it('names the marks in a legend under the chart, and no outline where no lane has one', () => {
    const legend = text(html.slice(html.indexOf('hatch-ambition-lanes__legend')));

    expect(legend).toContain('|The run so far|A day capabilities were delivered|Today|The likely finish|');
    expect(legend).not.toContain('Where it stood');
  });
});

describe('a lane', () => {
  const html = lanes();

  it('reads as one sentence to a screen reader', () => {
    expect(html).toContain(
      '<p class="hatch-visually-hidden">Pay by card. 7 of 9 capabilities delivered. Started 1 Oct. Capabilities were delivered on 2 days. Too early to say when it will finish. 2 more capabilities must be delivered before there is a forecast.</p>',
    );
  });

  it('holds the title, the bar without its legend, and the count', () => {
    const about = html.slice(html.indexOf('hatch-ambition-lane__about'), html.indexOf('hatch-ambition-lane__track'));

    expect(text(about)).toContain('|Pay by card|7 of 9 delivered|');
    expect(about).toContain('class="hatch-ambition-bar"');
    expect(about).not.toContain('hatch-ambition-legend');
    expect(about).not.toContain('HA-2');
  });

  it('has a run bar and a dot for each day, each one reachable by keyboard and named', () => {
    expect(count(html, 'class="hatch-ambition-lane__run"')).toBe(2);
    expect(count(html, 'class="hatch-ambition-lane__dot"')).toBe(3);
    /* And the one faded line of the ambition under way. */
    expect(count(html, 'tabindex="0" role="img"')).toBe(6);
    expect(html).toContain('aria-label="Started 1 Oct, 59 days so far"');
    expect(html).toContain('aria-label="1 capability delivered on 10 Oct">1</span>');
  });

  it('carries no title attribute, which would put a second tooltip over ours', () => {
    expect(html).not.toContain(' title="');
  });

  it('says the day a finished ambition finished, and only that one', () => {
    expect(count(html, 'hatch-ambition-lane__finished')).toBe(1);
    expect(html).toContain('>Finished 20 Nov</span>');
    expect(html).toContain('hatch-ambition-lanes__chart--after');
    expect(lanes('client', false, [ROWS[0]])).not.toContain('--after');
  });

  it('reads in the board’s words for the team, with the key beside the title', () => {
    const team = lanes('team');

    expect(team).toContain('Pay by card<span class="hatch-ambition-lane__key"> HA-2</span>');
    expect(text(team)).toContain('|7 of 9 hold|');
    expect(team).toContain('Pay by card (HA-2). 7 of 9 capabilities hold.');
  });

  it('draws no bar and no dot where there is nothing to draw', () => {
    const bare = row('HA-3', 'Not yet', {
      progress: {
        key: 'HA-3',
        title: 'Not yet',
        startedAt: null,
        deliveries: [],
        openEpics: [],
        now: figures(),
        atStart: figures(),
        moved: null,
      } as unknown as AmbitionProgress,
      capabilities: { total: 0, holds: 0, inFlight: 0, waitsOnPerson: 0, notStarted: 0 },
    });
    const html = lanes('client', false, [bare]);

    expect(html).not.toContain('hatch-ambition-lane__run');
    expect(html).not.toContain('hatch-ambition-lane__dot');
    expect(html).not.toContain('has no capabilities yet');
    expect(html).toContain('No start is recorded.');
  });
});

describe('the lanes on a phone', () => {
  const html = lanes('client', true);

  it('makes each lane a block: the title, its own months and pane, then the count', () => {
    const block = html.slice(html.indexOf('<li class="hatch-ambition-lane">'), html.indexOf('</li>'));

    expect(block.indexOf('hatch-ambition-lane__title')).toBeLessThan(block.indexOf('hatch-ambition-lanes__months'));
    expect(block.indexOf('hatch-ambition-lanes__months')).toBeLessThan(block.indexOf('hatch-ambition-lane__track'));
    expect(block.indexOf('hatch-ambition-lane__track')).toBeLessThan(block.indexOf('hatch-ambition-lane__count'));
    expect(text(block)).toContain('|7 of 9 delivered|');
    expect(block).not.toContain('hatch-ambition-bar');
  });

  it('draws an axis and today’s line in every block, and no shared one', () => {
    expect(count(html, 'class="hatch-ambition-lanes__axis"')).toBe(2);
    expect(count(html, 'class="hatch-ambition-lanes__today"')).toBe(2);
    expect(html).not.toContain('hatch-ambition-lanes__chart');
    expect(html).not.toContain('hatch-ambition-lanes__top');
  });

  it('says the day it finished after the count', () => {
    expect(text(html)).toContain('|7 of 9 delivered · Finished 20 Nov|');
    expect(html).not.toContain('hatch-ambition-lane__finished');
  });
});

/** A row with a forecast: where it stands, where it stood, and how it moved. */
function forecast(
  key: string,
  title: string,
  now: AmbitionProgress['now'],
  atStart: AmbitionProgress['now'] = figures(),
  moved: AmbitionProgress['moved'] = now.likely ? { kind: 'first', days: 0 } : null,
  over: Partial<AmbitionReportRow> = {},
): AmbitionReportRow {
  const base = row(key, title, over);

  return { ...base, progress: { ...base.progress, now, atStart, moved } };
}

const SOONER = forecast(
  'HA-4',
  'Sooner',
  figures(['2026-12-20', '2026-12-24']),
  figures(['2027-01-06', '2027-01-11']),
  { kind: 'sooner', days: -17 },
);
const LATER = forecast(
  'HA-5',
  'Later',
  figures(['2027-01-25', '2027-01-30']),
  figures(['2027-01-12', '2027-01-20']),
  { kind: 'later', days: 12 },
  { reason: '2 capabilities were added on 20 November' },
);
const COMPLETE = forecast('HA-6', 'Complete', figures(null, 'complete'), figures(['2027-01-06', '2027-01-11']));
const EARLY = forecast('HA-7', 'Early', figures());

/** The markup of one lane, by its title. */
const laneOf = (html: string, title: string) =>
  html.split('<li class="hatch-ambition-lane">').find((lane) => lane.includes(`>${title}<`))!;

describe('the likely finish on a desk', () => {
  const html = lanes('client', false, [SOONER, LATER, COMPLETE, EARLY]);

  it('puts the chip and the line under the count', () => {
    const about = (title: string) => {
      const lane = laneOf(html, title);

      return text(
        lane.slice(lane.indexOf('hatch-ambition-lane__about'), lane.indexOf('class="hatch-ambition-lane__track"')),
      );
    };

    expect(about('Sooner')).toContain('|7 of 9 delivered|17 days sooner|Likely 20 – 24 Dec|');
    expect(about('Later')).toContain('|12 days later|Likely 25 – 30 Jan 2027|');
    expect(about('Complete')).toContain('|Complete|Every capability delivered|');
    expect(about('Early')).toContain('|Too early to say|');
    expect(about('Early')).not.toContain('Likely');
  });

  it('draws the dotted line, the outline, the range, its dates and the move', () => {
    const lane = laneOf(html, 'Later');

    expect(lane).toContain('class="hatch-ambition-lane__ahead" ');
    expect(lane).toContain('aria-label="On 16 November the likely finish was 12 – 20 January 2027"');
    expect(lane).toContain(
      'aria-label="Likely to finish between 25 and 30 January 2027, at the pace so far"',
    );
    expect(text(lane)).toContain('|25 – 30 Jan 2027|');
    expect(text(lane)).toContain('|12 days later → 2 capabilities were added on 20 November|');
    expect(text(laneOf(html, 'Sooner'))).toContain('|← 17 days sooner|');
  });

  it('takes focus on the run, the outline and the range, and not on a line that leads to one', () => {
    expect(count(laneOf(html, 'Later'), 'tabindex="0" role="img"')).toBe(3);
  });

  it('draws no mark past today on a complete lane', () => {
    const lane = laneOf(html, 'Complete');

    for (const mark of ['__ahead', '__likely"', '__was', '__dates', '__move']) expect(lane).not.toContain(mark);
  });

  it('fades the line of a lane with no range, with its words and its tooltip', () => {
    const lane = laneOf(html, 'Early');

    expect(lane).toContain(
      'aria-label="2 more capabilities must be delivered before there is a forecast"',
    );
    expect(lane).toContain('hatch-ambition-lane__ahead--faded');
    expect(count(lane, '>Too early to say</span>')).toBe(2);
    expect(lane).not.toContain('hatch-ambition-lane__likely"');
  });

  it('adds the forecast to the sentence', () => {
    expect(html).toContain(
      'Likely to finish between 20 and 24 December, at the pace so far. That is 17 days sooner than at the start of the period.</p>',
    );
  });

  it('names the outline in the legend', () => {
    expect(text(html.slice(html.indexOf('hatch-ambition-lanes__legend')))).toContain(
      '|The likely finish|Where it stood at the start of the period|',
    );
  });

  it('cuts a range past 26 weeks, says its end date and keeps the gutter for it', () => {
    const far = forecast('HA-8', 'Far', figures(['2027-04-09', '2027-08-05']));
    const html = lanes('client', false, [far]);

    expect(html).toContain('hatch-ambition-lane__likely hatch-ambition-lane__likely--cut');
    expect(html).toContain('>to 5 Aug 2027</span>');
    expect(html).toContain('hatch-ambition-lanes__chart--after');
  });

  it('speaks the board’s words to the team', () => {
    const team = lanes('team', false, [COMPLETE, EARLY]);

    expect(text(team)).toContain('|Complete|Every capability holds|');
    expect(team).toContain('2 more capabilities must hold before there is a forecast');
  });
});

describe('the likely finish on a phone', () => {
  const html = lanes('client', true, [SOONER, LATER, COMPLETE, EARLY]);

  it('puts the chip beside the title', () => {
    const lane = laneOf(html, 'Sooner');
    const head = lane.slice(lane.indexOf('hatch-ambition-lane__head'), lane.indexOf('hatch-ambition-lane__plot'));

    expect(text(head)).toContain('|Sooner|17 days sooner|');
  });

  it('draws the marks with no labels', () => {
    for (const mark of ['__dates', '__move', '__label', '__to"']) expect(html).not.toContain(mark);
    expect(html).toContain('hatch-ambition-lane__likely"');
    expect(html).toContain('hatch-ambition-lane__was"');
    expect(html).toContain('hatch-ambition-lane__ahead--faded');
  });

  it('says it in the line under the lane', () => {
    expect(text(laneOf(html, 'Sooner'))).toContain('|7 of 9 delivered · likely 20 – 24 Dec|');
    expect(text(laneOf(html, 'Early'))).toContain('|7 of 9 delivered|');
    expect(text(laneOf(html, 'Complete'))).toContain('|Every capability delivered|');
  });
});

describe('a report with nothing to chart', () => {
  const drawn = (report: AmbitionReport | null) =>
    renderToStaticMarkup(<AmbitionLanes report={report} reader="client" now={NOW} offsetMinutes={0} />);

  it('draws nothing while it is on its way, and nothing for no ambition', () => {
    expect(drawn(null)).toBe('');
    expect(drawn({ ambitions: [] } as unknown as AmbitionReport)).toBe('');
  });
});
