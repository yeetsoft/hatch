import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { BARS, flowHref, splitSentence } from '../lib/boardHealth';
import type { HealthWindow } from '../lib/boardHealth';
import { dialogTitle, legend, markedWords, movedSummary } from '../lib/boardHealthDialog';
import type { Tile } from '../lib/boardHealth';
import { LANE_LEGEND } from '../lib/boardHealthLanes';
import { sampleHealth } from '../lib/boardHealthSample';
import type { BoardHealth, BoardHealthLane } from '../types';
import { BoardHealthDialog } from './BoardHealthDialog';

const escape = (text: string): string => text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

const TILES: Tile[] = ['moved', 'inFlight', 'oldest', 'waiting'];

/** One open dialog over `answer`, as the strip mounts it. */
function dialog(
  tile: Tile,
  answer: BoardHealth,
  index: number | null = null,
  window: HealthWindow = '8h',
  href?: string,
  pastOnly = false,
) {
  return renderToStaticMarkup(
    <MemoryRouter>
      <BoardHealthDialog
        tile={tile}
        answer={answer}
        index={index}
        onIndex={() => {}}
        window={window}
        onWindow={() => {}}
        onClose={() => {}}
        href={href}
        pastOnly={pastOnly}
      />
    </MemoryRouter>,
  );
}

describe('the health dialogs', () => {
  it.each(TILES)('opens the %s dialog as a modal, titled with the tile and the window', (tile) => {
    const answer = sampleHealth();
    const html = dialog(tile, answer);

    expect(html).toContain('role="dialog"');
    expect(html).toContain('aria-modal="true"');
    expect(html).toContain(`>${escape(dialogTitle(tile, answer))}</h3>`);
    expect(html).toContain(`data-dialog="${tile}"`);
  });

  it('marks nothing as a tile, so the strip\'s own tile selectors and counts leave it alone', () => {
    for (const tile of TILES) {
      const html = dialog(tile, sampleHealth(), 3);

      expect(html).not.toContain('data-tile');
      expect(html).not.toContain('hatch-health-moment');
    }
  });

  it.each(TILES)('puts the window control in the %s dialog, the answer\'s own choice pressed', (tile) => {
    const html = dialog(tile, sampleHealth(), null, '12h');
    const buttons = html.match(/<button[^>]*hatch-health-window[^>]*>[^<]*<\/button>/g) ?? [];

    expect(buttons).toHaveLength(5);
    expect(buttons.find((b) => b.includes('aria-pressed="true"'))).toContain('>12h<');
  });

  it.each(TILES)('names every mark of the %s chart in its legend', (tile) => {
    const html = dialog(tile, sampleHealth());

    for (const mark of legend(tile)) {
      expect(html).toContain(`data-mark="${mark.key}"`);
      expect(html).toContain(escape(mark.label));
    }
  });

  it('draws the scale\'s top at the side and the times along the bottom', () => {
    const html = dialog('moved', sampleHealth());

    expect(html).toContain('data-part="scale-top">4<');
    expect(html.match(/class="hatch-health-dialog-tick[ "]/g)).toHaveLength(5);
    expect(html).toContain('hatch-health-dialog-tick--end');
  });

  it('draws the chart at the size it measures, and never stretched', () => {
    const html = dialog('moved', sampleHealth());

    expect(html).toContain('viewBox="0 0 480 200"');
    expect(html).not.toContain('preserveAspectRatio');
  });

  it('draws the marked line only when a bar is marked', () => {
    expect(dialog('oldest', sampleHealth())).not.toContain('hatch-health-dialog-moment');
    expect(dialog('oldest', sampleHealth(), 3).match(/hatch-health-dialog-moment/g)).toHaveLength(1);
  });

  it.each(TILES)('says the %s dialog\'s marked bar in words, and the window\'s at rest', (tile) => {
    const answer = sampleHealth();

    for (const index of [null, 5]) {
      expect(dialog(tile, answer, index)).toContain(`data-part="words" aria-live="polite">${escape(markedWords(tile, answer, index))}<`);
    }
  });

  it('makes the chart a focusable group that says how to mark a moment', () => {
    const html = dialog('waiting', sampleHealth());

    expect(html).toMatch(/data-part="chart" tabindex="0" role="group" aria-label="Waiting on you, last 8h\. Arrow keys mark a moment\."/);
  });
});

describe('the Moved dialog', () => {
  it('stacks 24 bars and tells the three sources apart by pattern as well as shade', () => {
    const html = dialog('moved', sampleHealth());

    expect(html.match(/data-bar="/g)).toHaveLength(BARS);
    expect(html.match(/<pattern /g)?.length).toBeGreaterThanOrEqual(3);
    for (const source of ['runner', 'person']) expect(html).toContain(`hatch-health-dialog-seg--${source}`);
    expect(html).toContain('patternTransform="rotate(45)"');
    expect(html).toContain('<circle');
  });

  it('points every segment\'s fill at a pattern the chart defines', () => {
    const html = dialog('moved', sampleHealth());
    const used = [...html.matchAll(/fill="url\(#([^)]+)\)"/g)].map((m) => m[1]);
    const defined = [...html.matchAll(/<pattern id="([^"]+)"/g)].map((m) => m[1]);

    expect(used.length).toBeGreaterThan(0);
    for (const id of used) expect(defined).toContain(id);
  });

  it('gives each source\'s total, the window\'s, and the window before', () => {
    const answer = sampleHealth({ previousTotal: 31 });
    const html = dialog('moved', answer);

    for (const row of movedSummary(answer)) {
      expect(html).toContain(`data-row="${row.key}"`);
      expect(html).toContain(`<dt>${escape(row.label)}</dt><dd>${row.value}</dd>`);
    }
  });
});

describe('the In flight dialog', () => {
  it('draws the three bands, 24 points along each edge', () => {
    const html = dialog('inFlight', sampleHealth());

    for (const band of ['done', 'inflight', 'waiting']) {
      const points = new RegExp(`hatch-health-band--${band}" points="([^"]*)"`).exec(html)?.[1] ?? '';

      expect(points.split(' ')).toHaveLength(BARS * 2);
    }
  });

  it('gives each band\'s count at the marked bar, and at rest from the last', () => {
    const answer = sampleHealth();

    expect(dialog('inFlight', answer, 5)).toContain('<dt>Done</dt><dd>5</dd>');
    expect(dialog('inFlight', answer)).toContain(`<dt>Done</dt><dd>${BARS - 1}</dd>`);
  });

  it('links to the cumulative flow report, on the tile\'s own address', () => {
    const answer = sampleHealth();
    const href = flowHref(answer, ['AER']);
    const html = dialog('inFlight', answer, null, '8h', href);

    expect(html).toContain(`href="${escape(href)}"`);
    expect(html).toContain('Open the cumulative flow report');
  });

  it('draws no link when it is given no address', () => {
    expect(dialog('inFlight', sampleHealth())).not.toContain('Open the cumulative flow report');
  });
});

/** The `<polygon>`s the chart draws, by mark. */
const polygons = (html: string): { mark: string; points: string }[] =>
  [...html.matchAll(/<polygon class="hatch-health-dialog-seg hatch-health-dialog-seg--(\w+)"[^>]*? points="([^"]*)"/g)].map((m) => ({
    mark: m[1],
    points: m[2],
  }));

/** The sample with some bar holding issues in a column with no normal yet. */
const withGrey = (): BoardHealth => {
  const answer = sampleHealth();
  const bars = answer.bars.map((bar, i) => (i === 4 ? { ...bar, ages: { ...bar.ages, noNormal: 2 } } : bar));

  return { ...answer, bars };
};

describe('the Oldest in flight dialog', () => {
  it('draws the tile\'s three age bands, each a polygon over every bar, and no grey band without a use for it', () => {
    const html = dialog('oldest', sampleHealth());
    const drawn = polygons(html);

    expect(drawn.map((p) => p.mark)).toEqual(['healthy', 'aging', 'pastNormal']);
    for (const p of drawn) expect(p.points.split(' ')).toHaveLength(BARS * 2);
    expect(html).not.toContain('hatch-health-dialog-seg--noNormal');
    expect(html).not.toContain('>No normal yet<');
    expect(html).not.toMatch(/<pattern id="hd-[^"-]+-noNormal"/);
  });

  it('fills each band with its own pattern, so the pattern shows rather than a flat colour', () => {
    const html = dialog('oldest', withGrey());

    for (const mark of ['healthy', 'aging', 'pastNormal', 'noNormal']) {
      expect(html).toMatch(new RegExp(`<pattern id="hd-[^"-]+-${mark}"`));
      expect(html).toMatch(new RegExp(`seg--${mark}" fill="url\\(#hd-[^"-]+-${mark}\\)"`));
    }
    expect(html).not.toContain('hatch-health-band');
  });

  it('adds the grey band, its legend entry and its pattern when a bar has an issue with no normal yet', () => {
    const html = dialog('oldest', withGrey());

    expect(polygons(html).map((p) => p.mark)).toEqual(['healthy', 'aging', 'pastNormal', 'noNormal']);
    expect(html).toContain('>No normal yet<');
    expect(html).toContain('data-mark="noNormal"');
  });

  it('names every band it draws in the legend, no more and no fewer', () => {
    for (const answer of [sampleHealth(), withGrey()]) {
      const html = dialog('oldest', answer);

      expect(html.match(/<li data-mark=/g)).toHaveLength(polygons(html).length);
      expect(html.match(/<li data-mark=/g)).toHaveLength(legend('oldest', answer).length);
    }
  });

  it('reads the side scale as a count of issues', () => {
    expect(dialog('oldest', sampleHealth())).toContain('<span data-part="scale-top">5</span>');
  });

  it('has no line and no dot any more', () => {
    for (const answer of [sampleHealth(), withGrey()]) {
      const html = dialog('oldest', answer, 5);

      expect(html).not.toContain('hatch-health-dialog-line');
      expect(html).not.toContain('hatch-health-dialog-dot');
    }
  });

  it('says the oldest stay and the split for a marked bar', () => {
    const answer = withGrey();
    const words = /data-part="words"[^>]*>([^<]*)</.exec(dialog('oldest', answer, 4))?.[1] ?? '';

    expect(words).toBe(escape(markedWords('oldest', answer, 4)));
    expect(words).toContain(splitSentence(answer.bars[4].ages));
    expect(words).toContain('2 no normal yet');
  });
});

describe('the Waiting on you dialog', () => {
  it('draws pull requests and questions as two areas told apart by pattern', () => {
    const html = dialog('waiting', sampleHealth());

    expect(html).toContain('hatch-health-dialog-seg--pullRequests');
    expect(html).toContain('hatch-health-dialog-seg--questions');
    // Two in the chart, and the legend's swatches draw the same two.
    expect(html.match(/<pattern id="hd-[^"-]+-(?:pullRequests|questions)"/g)).toHaveLength(2);
    expect(html.match(/<pattern id="[^"]*-swatch-/g)).toHaveLength(2);
    expect(html.match(/hatch-health-dialog-edge/g)).toHaveLength(2);
  });

  it('says how long the oldest has waited, from the last bar', () => {
    const answer = sampleHealth();
    const bars = answer.bars.map((bar, i) =>
      i === BARS - 1 ? { ...bar, waitingPullRequests: 1, waitingQuestions: 0, oldestWaitSeconds: 7800 } : bar,
    );

    expect(dialog('waiting', { ...answer, bars })).toContain('Now: oldest waited 2h 10m');
  });
});

const lane = (name: string, over: Partial<BoardHealthLane> = {}): BoardHealthLane => ({
  name,
  up: true,
  paused: false,
  lastSeenAt: '2026-11-22T15:40:00.000Z',
  cells: Array.from({ length: BARS }, () => ({ state: 'working', why: null, until: null })),
  ...over,
});

/** Twelve lanes - four more than the tile draws - with each standing among them. */
function twelve(): BoardHealth {
  const lanes = Array.from({ length: 12 }, (_, i) => lane(`runner-${i}`, { paused: i === 1, up: i !== 2 }));

  return sampleHealth({ runners: { up: 11, paused: 1, withLane: 12, lanes } });
}

describe('the Runners dialog', () => {
  it('opens as a modal titled with the tile and the window, with the window control', () => {
    const answer = twelve();
    const html = dialog('runners', answer);

    expect(html).toContain('role="dialog"');
    expect(html).toContain(`>${escape(dialogTitle('runners', answer))}</h3>`);
    expect(html).toContain('>Runners, last 8h</h3>');
    expect(html).toContain('data-dialog="runners"');
    expect(html.match(/<button[^>]*hatch-health-window[^>]*>/g)).toHaveLength(5);
  });

  it('draws a row for every lane, with no cap of eight', () => {
    const html = dialog('runners', twelve());

    expect(html.match(/class="hatch-health-dialog-lane"/g)).toHaveLength(12);
    expect(html.match(/class="hatch-health-dialog-lane-cells"/g)).toHaveLength(12);
    for (let i = 0; i < 12; i++) expect(html).toContain(`>runner-${i}</strong>`);
    expect(html).not.toContain('not drawn');
  });

  it('gives each row 24 cells, each titled with whose it is', () => {
    const html = dialog('runners', twelve());

    expect(html.match(/hatch-health-lane-cell /g)).toHaveLength(12 * BARS + LANE_LEGEND.length);
    expect(html.match(/title="runner-3: working"/g)).toHaveLength(BARS);
  });

  it('titles an out-of-usage cell with the reset where the record has one', () => {
    const until = '2026-11-22T14:00:00.000Z';
    const time = new Date(until).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
    const cells = (u: string | null) => Array.from({ length: BARS }, () => ({ state: 'down' as const, why: 'out-of-usage', until: u }));
    const answer = sampleHealth({
      runners: { up: 2, paused: 0, withLane: 2, lanes: [lane('spent', { cells: cells(until) }), lane('old', { cells: cells(null) })] },
    });

    const html = dialog('runners', answer);
    expect(html.match(new RegExp(`title="spent: out of usage until ${time}"`, 'g'))).toHaveLength(BARS);
    expect(html.match(/title="old: out of usage"/g)).toHaveLength(BARS);
  });

  it("says each runner's standing and when it was last heard from", () => {
    const html = dialog('runners', twelve());

    expect(html).toContain('data-part="standing">up<');
    expect(html).toContain('data-part="standing">paused<');
    expect(html).toContain('data-part="standing">not up<');
    expect(html.match(/data-part="heard">last heard at /g)).toHaveLength(12);
  });

  it('shows all seven legend lines at once, each with a swatch and its words', () => {
    const html = dialog('runners', twelve());

    for (const line of LANE_LEGEND) {
      expect(html).toContain(`<strong>${escape(line.title)}</strong>`);
      expect(html).toContain(escape(line.body));
      expect(html).toContain(`hatch-health-lane-cell--${line.state}`);
    }
    expect(html.match(/hatch-health-dialog-lane-swatch/g)).toHaveLength(LANE_LEGEND.length);
  });

  it('says how many lanes there are at the side', () => {
    expect(dialog('runners', twelve())).toContain('hatch-health-dialog-note">12 lanes<');
    expect(dialog('runners', sampleHealth())).toContain('hatch-health-dialog-note">3 lanes<');
  });

  it('scrolls in a box that is the focusable chart, with the axis as its last child', () => {
    const html = dialog('runners', twelve());

    expect(html).toContain('class="hatch-health-dialog-lanes" data-part="chart" tabindex="0" role="group"');
    expect(html.indexOf('hatch-health-dialog-lane-axis')).toBeGreaterThan(html.lastIndexOf('class="hatch-health-dialog-lane"'));
    expect(html.match(/class="hatch-health-dialog-tick[ "]/g)).toHaveLength(5);
  });

  it("is no tile and draws no svg chart, so the strip's own selectors leave it alone", () => {
    for (const index of [null, 3]) {
      const html = dialog('runners', twelve(), index);

      expect(html).not.toContain('data-tile');
      expect(html).not.toContain('hatch-health-moment');
      expect(html).not.toContain('<svg');
      expect(html).not.toContain('data-part="scale-top"');
    }
  });

  it("draws the marked line only when a bar is marked, over the cells' column", () => {
    expect(dialog('runners', twelve())).not.toContain('hatch-health-dialog-lane-moment');

    const html = dialog('runners', twelve(), 5);

    expect(html.match(/hatch-health-dialog-lane-moment/g)).toHaveLength(1);
    expect(html).toContain(`* (5 + 0.5) / ${BARS})`);
    expect(html).toContain('var(--hatch-lane-name)');
  });

  it("says each runner's state at the marked bar, and counts them at rest", () => {
    const answer = twelve();
    const marked = dialog('runners', answer, 5);

    expect(dialog('runners', answer)).toContain('12 runners, 11 up, 1 paused');
    for (let i = 0; i < 12; i++) expect(marked).toContain(`runner-${i} working`);
  });

  it('says so in one line when no runner was up, and draws no marker', () => {
    const none = sampleHealth({ runners: { up: 0, paused: 0, withLane: 0, lanes: [] } });
    const html = dialog('runners', none, 5);

    expect(html).toContain('No runner was up in this window');
    expect(html).not.toContain('hatch-health-dialog-lane-moment');
    expect(html).not.toContain('class="hatch-health-dialog-lane"');
    expect(html).toContain('0 lanes');
  });
});

describe('the Oldest dialog list of issues', () => {
  const list = (html: string): string => /<ul class="hatch-health-dialog-issues"[\s\S]*?<\/ul>/.exec(html)?.[0] ?? '';
  const rowsOf = (html: string): string[] => list(html).match(/<li>[\s\S]*?<\/li>/g) ?? [];

  it('is drawn under the legend, for Oldest only', () => {
    const html = dialog('oldest', sampleHealth());

    expect(html.indexOf('aria-label="Legend"')).toBeLessThan(html.indexOf('data-part="issues"'));
    for (const tile of TILES.filter((t) => t !== 'oldest')) expect(dialog(tile, sampleHealth())).not.toContain('data-part="issues"');
    expect(dialog('runners', sampleHealth())).not.toContain('data-part="issues"');
  });

  it('draws every issue, each one link to the issue with its column and time', () => {
    const rows = rowsOf(dialog('oldest', sampleHealth()));

    expect(rows).toHaveLength(5);
    expect(rows[0]).toContain('href="/issues/HA-101"');
    expect(rows[0]).toContain('<strong>HA-101</strong> The oldest issue in flight');
    expect(rows[0]).toContain('In Progress · 4h');
    expect(rows[0].match(/<a /g)).toHaveLength(1);
  });

  it('says each band in words, and draws the sign on those past normal', () => {
    const rows = rowsOf(dialog('oldest', sampleHealth()));

    expect(rows.filter((row) => row.includes('⚠'))).toHaveLength(2);
    expect(rows[0]).toContain('past normal');
    expect(rows[2]).toContain('aging');
    expect(rows[3]).toContain('healthy');
  });

  it('draws a bar and its tick on each row, and none for a column with no normal', () => {
    const base = sampleHealth().inFlightIssues[0];
    const none = { ...base, key: 'HA-9', normalSeconds: null, band: 'noNormal' as const };
    const [withBar, without] = rowsOf(dialog('oldest', sampleHealth({ inFlightIssues: [base, none] })));

    expect(withBar).toContain('hatch-health-dialog-issue-fill');
    expect(withBar).toContain('hatch-health-dialog-issue-normal');
    expect(without).not.toContain('hatch-health-dialog-issue-track');
    expect(without).toContain('no normal yet');
  });

  it('has a two-way control with a count on each side, from the issues', () => {
    const html = dialog('oldest', sampleHealth());

    expect(html).toMatch(/aria-pressed="true"[^>]*>All 5</);
    expect(html).toMatch(/aria-pressed="false"[^>]*>Past normal 2</);
  });

  it('opens narrowed to past normal when asked, with the control saying so', () => {
    const html = dialog('oldest', sampleHealth(), null, '8h', undefined, true);

    expect(rowsOf(html)).toHaveLength(2);
    expect(html).toMatch(/aria-pressed="true"[^>]*>Past normal 2</);
    expect(html).toMatch(/aria-pressed="false"[^>]*>All 5</);
  });

  it('says so when nothing is past normal or nothing is in flight', () => {
    const base = sampleHealth().inFlightIssues[3];
    const calm = dialog('oldest', sampleHealth({ pastNormal: 0, inFlightIssues: [base] }), null, '8h', undefined, true);

    expect(calm).toContain('No issue is past normal');
    expect(dialog('oldest', sampleHealth({ pastNormal: 0, inFlightIssues: [] }))).toContain('Nothing is in flight');
  });
});
