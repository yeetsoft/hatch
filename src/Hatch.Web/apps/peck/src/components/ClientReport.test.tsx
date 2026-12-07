import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { ListReport } from '../keep/report';
import { clientReport, leftOutWords } from '../lib/clientReport';
import type { Period } from '../lib/reportPeriod';
import { emptyReport, sampleReport } from '../lib/reportSamples';
import { ClientReport } from './ClientReport';
import { ReportSwitch } from './ReportSwitch';
import { SendPanel } from './SendPanel';

const now = new Date(2026, 11, 7, 12);
const period: Period = { kind: 'week', first: '2026-11-30' };

const answerOf = (report: ListReport, hours = false) => clientReport({ report, period, now, ownerName: 'Mary', hours });
const draw = (report: ListReport) => renderToStaticMarkup(<ClientReport answer={answerOf(report)} listKey="PECK" />);
const words = (markup: string) => markup.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ');

/** Five todos Theo asked, one Mary asked and one nobody did. */
function busy(): ListReport {
  const at = '2026-12-01T09:00:00+00:00';
  const todo = (key: string, name: string | null) => ({ key, title: `Chore ${key}`, askedBy: name === null ? null : { name, personId: null }, state: 'done' as const, at });
  return { ...emptyReport(), wentOut: ['A-1', 'A-2', 'A-3', 'A-4', 'A-5'].map((key) => todo(key, 'Theo')).concat([todo('A-6', 'Mary'), todo('A-7', null)]) };
}

describe('<ClientReport>', () => {
  it('draws the sentences, then Delivered in groups, then what engineering shipped', () => {
    const text = words(draw(sampleReport()));

    expect(text).toContain('In the week of 30 Nov, 2 things were done.');
    expect(text.indexOf('Delivered')).toBeLessThan(text.indexOf('Shipped by engineering'));
    expect(text).toContain('For Theo · 1');
    // Mary is the reader here: what she asked stands under "Also done".
    expect(text).toContain('Also done Paint the door');
    expect(text).toContain('HA-1');
    expect(text).toContain('and 1 more');
  });

  it('shows three todos of a group and a control for the rest, with each line a link to its todo', () => {
    const markup = draw(busy());

    expect(markup).toContain('href="/peck/lists/PECK/todos/A-3"');
    expect(markup).not.toContain('Chore A-4');
    expect(markup).toContain('aria-expanded="false">Show 2 more</button>');
    // The group of two has none to show.
    expect(markup.match(/Show \d+ more/g)).toHaveLength(1);
    expect(markup).toContain('Chore A-6');
    expect(markup).toContain('Chore A-7');
  });

  it('heads the reader’s own asks and nobody’s "Also done", with no "For" and no "You"', () => {
    const text = words(draw(busy()));

    expect(text).toContain('Also done');
    expect(text).not.toContain('For Mary');
    expect(text).not.toContain('You');
  });

  it('opens a shipped ticket on the board, and draws no section where nothing shipped or was done', () => {
    expect(draw(sampleReport())).toContain('href="/issues/HA-1" target="_blank" rel="noopener noreferrer"');

    const markup = draw(emptyReport());
    expect(words(markup)).toContain('Nothing was delivered in the week of 30 Nov.');
    expect(markup).not.toContain('Delivered');
    expect(markup).not.toContain('Shipped by engineering');
  });

  it('is one line where no shipped ticket is named', () => {
    const report = { ...emptyReport(), shipped: [{ key: '', title: '' }, { key: '', title: '' }] };
    const text = words(draw(report));

    expect(text).toContain('2 tickets shipped.');
    expect(text).not.toContain('and 2 more');
  });

  it('never draws the report page’s own tiles, chart or table', () => {
    const markup = draw(sampleReport());
    expect(markup).not.toContain('peck-report-tiles');
    expect(markup).not.toContain('peck-report-table');
    expect(markup).not.toContain('Who asked');
  });
});

describe('<ClientReport paper>', () => {
  const draw = (report: ListReport) => renderToStaticMarkup(<ClientReport answer={answerOf(report)} listKey="PECK" paper />);

  it('shows every todo of a group, with none of them a link, and no "Show more"', () => {
    const markup = draw(busy());

    expect(markup).not.toContain('<a ');
    expect(markup).not.toContain('<button');
    expect(markup).not.toMatch(/Show \d+ more/);
    expect(markup).toContain('Chore A-1');
    expect(markup).toContain('Chore A-4');
    expect(markup).toContain('Chore A-5');
    expect(markup).toContain('Chore A-6');
    expect(markup).toContain('Chore A-7');
  });

  it('draws a shipped ticket as plain text, with no link to the board', () => {
    const markup = draw(sampleReport());

    expect(markup).not.toContain('<a ');
    expect(markup).toContain('HA-1');
    expect(words(markup)).toContain('A first ticket');
  });
});

describe('<SendPanel>', () => {
  const panel = (props: Partial<Parameters<typeof SendPanel>[0]> = {}) =>
    renderToStaticMarkup(
      <SendPanel leftOut={{ todos: 3, countedSeconds: 7800 }} offered seconds={5400} hoursOn={false} onHours={() => undefined} {...props}>
        <button type="button">Copy</button>
      </SendPanel>,
    );

  it('says this is what you send, that clients never see Peck, and how many were left out', () => {
    const text = words(panel());

    expect(text).toContain('Send it');
    expect(text).toContain('This is what you send. Clients never see Peck.');
    expect(text).toContain('3 todos were left out.');
    expect(text).not.toContain('between them');
  });

  it('offers "Include hours" unticked, the hours beside it, and holds the buttons put in it', () => {
    const markup = panel();

    expect(markup).toMatch(/<input type="checkbox"[^>]*>/);
    expect(markup).not.toContain('checked=""');
    expect(words(markup)).toContain('Include hours 1 h 30 min');
    expect(markup).toContain('<button type="button">Copy</button>');
    expect(markup.indexOf('<aside')).toBe(0);
  });

  it('says the time the left-out todos had, with the tick on', () => {
    const markup = panel({ hoursOn: true });

    expect(markup).toContain('checked=""');
    expect(words(markup)).toContain('3 todos were left out, with 2 h 10 min between them.');
  });

  it('does not offer the tick where no time was kept', () => {
    const text = words(panel({ offered: false, seconds: 0, hoursOn: true }));

    expect(text).not.toContain('Include hours');
    expect(text).toContain('3 todos were left out.');
  });

  it('says one todo, and nothing, in words', () => {
    expect(leftOutWords({ todos: 1, countedSeconds: 0 }, true)).toBe('1 todo was left out.');
    expect(leftOutWords({ todos: 0, countedSeconds: 0 }, false)).toBe('Nothing was left out.');
    expect(leftOutWords({ todos: 0, countedSeconds: 600 }, true)).toBe('Nothing was left out.');
  });
});

describe('<ReportSwitch>', () => {
  const draws = (reader: 'person' | 'client') => renderToStaticMarkup(<ReportSwitch reader={reader} listName="Fern Street" onChoose={() => undefined} />);

  it('is a group named "Written for" of two buttons, For you and For the list', () => {
    const markup = draws('person');

    expect(markup).toContain('role="group" aria-label="Written for"');
    expect(markup).toContain('aria-pressed="true">For you</button>');
    expect(markup).toContain('aria-pressed="false">For Fern Street</button>');
  });

  it('presses the client’s button where the client’s version is read', () => {
    const markup = draws('client');

    expect(markup).toContain('aria-pressed="false">For you</button>');
    expect(markup).toContain('aria-pressed="true">For Fern Street</button>');
  });
});
