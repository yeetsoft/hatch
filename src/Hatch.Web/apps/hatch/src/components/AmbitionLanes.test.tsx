import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { AmbitionLanes, AmbitionLanesBody } from './AmbitionLanes';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionProgress, AmbitionReport, AmbitionReportRow } from '../types';

/* No DOM runner: the lanes are rendered from props, so what each lane says and
   which marks it holds are checked as text. Where they stand, the colours and
   the tooltips are the driver case's. */

const NOW = new Date('2026-11-29T12:00:00Z');

const row = (key: string, title: string, over: Partial<AmbitionReportRow> = {}, days: string[] = []): AmbitionReportRow =>
  ({
    progress: {
      key,
      title,
      startedAt: '2026-10-01T09:00:00Z',
      deliveries: days.map((day, i) => ({
        day,
        count: 1,
        capabilities: [{ id: i + 1, position: i + 1, statement: `Statement ${i + 1}` }],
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

  it('names the three marks in a legend under the chart', () => {
    expect(text(html.slice(html.indexOf('hatch-ambition-lanes__legend')))).toContain(
      '|The run so far|A day capabilities were delivered|Today|',
    );
  });
});

describe('a lane', () => {
  const html = lanes();

  it('reads as one sentence to a screen reader', () => {
    expect(html).toContain(
      '<p class="hatch-visually-hidden">Pay by card. 7 of 9 capabilities delivered. Started 1 Oct. Capabilities were delivered on 2 days.</p>',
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
    expect(count(html, 'tabindex="0" role="img"')).toBe(5);
    expect(html).toContain('aria-label="Started 1 Oct, 59 days so far"');
    expect(html).toContain('aria-label="1 capability delivered on 10 Oct">1</span>');
  });

  it('carries no title attribute, which would put a second tooltip over ours', () => {
    expect(html).not.toContain(' title="');
  });

  it('says the day a finished ambition finished, and only that one', () => {
    expect(count(html, 'hatch-ambition-lane__finished')).toBe(1);
    expect(html).toContain('>Finished 20 Nov</span>');
    expect(html).toContain('hatch-ambition-lanes__chart--finished');
    expect(lanes('client', false, [ROWS[0]])).not.toContain('--finished');
  });

  it('reads in the board’s words for the team, with the key beside the title', () => {
    const team = lanes('team');

    expect(team).toContain('Pay by card<span class="hatch-ambition-lane__key"> HA-2</span>');
    expect(text(team)).toContain('|7 of 9 hold|');
    expect(team).toContain('Pay by card (HA-2). 7 of 9 capabilities hold.');
  });

  it('draws no bar and no dot where there is nothing to draw', () => {
    const bare = row('HA-3', 'Not yet', {
      progress: { key: 'HA-3', title: 'Not yet', startedAt: null, deliveries: [] } as unknown as AmbitionProgress,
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

describe('a report with nothing to chart', () => {
  const drawn = (report: AmbitionReport | null) =>
    renderToStaticMarkup(<AmbitionLanes report={report} reader="client" now={NOW} offsetMinutes={0} />);

  it('draws nothing while it is on its way, and nothing for no ambition', () => {
    expect(drawn(null)).toBe('');
    expect(drawn({ ambitions: [] } as unknown as AmbitionReport)).toBe('');
  });
});
