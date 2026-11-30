import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AmbitionReportBody } from './AmbitionReport';
import { AmbitionsPage } from '../pages/AmbitionsPage';
import type { AmbitionReport, Project } from '../types';

/* No DOM runner: the report is rendered from props, and the page from an
   address, to say which mode it draws. Static rendering runs no effect, so
   what each mode reads is the driver case's to check. */

/* The page is imported whole, and reaches the client logger, which reads
   `window` and more as it loads. Nothing here logs. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const project = (id: number, name: string, logoUpdatedAt: string | null = null) =>
  ({ id, key: name.slice(0, 3).toUpperCase(), name, color: null, icon: null, logoUpdatedAt }) as Project;

const NOW = new Date(2026, 10, 29, 12, 0);

const body = (projects: Project[], isScoped = false) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <AmbitionReportBody projects={projects} isScoped={isScoped} now={NOW} onView={() => {}} />
    </MemoryRouter>,
  );

const at = (address: string) =>
  renderToStaticMarkup(
    <MemoryRouter initialEntries={[address]}>
      <AmbitionsPage />
    </MemoryRouter>,
  );

const pressed = (html: string) => /aria-pressed="true">([^<]*)</.exec(html)?.[1];

describe('the report heading', () => {
  it('has the switch beside the title and outside it, with Report pressed', () => {
    const html = body([project(1, 'Alpha')]);

    expect(html).toContain('<h1>Ambitions</h1><div class="hatch-page-header__switch">');
    expect(html).toContain('role="group" aria-label="View"');
    const view = /aria-label="View"[^]*?<\/div>/.exec(html)?.[0] ?? '';
    expect(view.match(/aria-pressed=/g)).toHaveLength(2);
    expect(pressed(view)).toBe('Report');
  });

  it('draws no New ambition, no tiles and no rows', () => {
    const html = body([project(1, 'Alpha')]);

    expect(html).not.toContain('New ambition');
    expect(html).not.toContain('hatch-page-header__actions');
    expect(html).not.toContain('hatch-ambition-tiles');
    expect(html).not.toContain('hatch-ambition-list');
  });
});

describe('the masthead', () => {
  it('reads Progress report over the title, then the date over the period', () => {
    const html = body([project(1, 'Alpha')]);

    expect(html).toContain('aria-label="Progress report"');
    expect(html.replace(/<[^>]*>/g, '|').replace(/\|+/g, '|')).toContain(
      '|Progress report|Alpha|29 November 2026|Covering 16 – 29 November 2026|',
    );
    expect(html).toContain('<time class="hatch-ambition-report-date" dateTime="2026-11-29">');
  });

  it('draws the logo of the one project, before its name and unheard', () => {
    const html = body([project(1, 'Alpha', '2026-01-01T00:00:00Z')]);

    expect(html).toContain('<span class="hatch-ambition-report-logo" aria-hidden="true">');
    expect(html).toContain('src="/api/projects/1/logo?v=');
    expect(html.indexOf('hatch-ambition-report-logo')).toBeLessThan(html.indexOf('<span>Alpha</span>'));
  });

  it('draws no mark for a project with no logo', () => {
    expect(body([project(1, 'Alpha')])).not.toContain('hatch-project-mark');
  });

  it('names the projects in scope, with no logo', () => {
    const logos = '2026-01-01T00:00:00Z';
    const html = body([project(1, 'Alpha', logos), project(2, 'Beta', logos), project(3, 'Gamma', logos)], true);

    expect(html).toContain('<span>Alpha, Beta and Gamma</span>');
    expect(html).not.toContain('hatch-project-mark');
  });

  it('reads Every project where no scope is chosen', () => {
    expect(body([project(1, 'Alpha'), project(2, 'Beta')])).toContain('<span>Every project</span>');
  });
});

describe('the mode the address names', () => {
  it('draws the report for view=report', () => {
    expect(at('/ambitions?view=report')).toContain('hatch-ambition-report-sheet');
  });

  it.each(['/ambitions', '/ambitions?view=steer', '/ambitions?view=Report'])('draws Steer for %s', (address) => {
    const html = at(address);

    expect(html).not.toContain('hatch-ambition-report-sheet');
    expect(html).toContain('Loading…');
  });
});

const text = (html: string) => html.replace(/<[^>]*>/g, '|').replace(/\|+/g, '|');

describe('the toolbar', () => {
  it('sits between the heading and the sheet: Covering, Written for, Share', () => {
    const html = body([project(1, 'Alpha')]);
    const toolbar = html.indexOf('hatch-ambition-report-toolbar');

    expect(toolbar).toBeGreaterThan(html.indexOf('<h1>Ambitions</h1>'));
    expect(toolbar).toBeLessThan(html.indexOf('hatch-ambition-report-sheet'));
    expect(html.indexOf('>Covering<')).toBeLessThan(html.indexOf('>Written for<'));
    expect(html.indexOf('>Written for<')).toBeLessThan(html.indexOf('>Share'));
  });

  it('offers the three periods, two weeks selected where none is given', () => {
    const html = body([project(1, 'Alpha')]);

    expect(html).toContain('<option value="2w" selected="">Last 2 weeks</option>');
    expect(html).toContain('<option value="4w">Last 4 weeks</option>');
    expect(html).toContain('<option value="start">Since each ambition started</option>');
  });

  it('shows the period it is given as selected', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <AmbitionReportBody projects={[project(1, 'Alpha')]} isScoped={false} now={NOW} covering="start" onView={() => {}} />
      </MemoryRouter>,
    );

    expect(html).toContain('<option value="start" selected="">');
  });

  it('draws Client | Team as a switch with Client pressed by default, and Team where given', () => {
    const html = body([project(1, 'Alpha')]);
    const group = /aria-label="Written for"[^]*?<\/div>/.exec(html)?.[0] ?? '';

    expect(group.match(/aria-pressed=/g)).toHaveLength(2);
    expect(group.indexOf('Client')).toBeLessThan(group.indexOf('Team'));
    expect(pressed(group)).toBe('Client');

    const team = renderToStaticMarkup(
      <MemoryRouter>
        <AmbitionReportBody projects={[project(1, 'Alpha')]} isScoped={false} now={NOW} reader="team" onView={() => {}} />
      </MemoryRouter>,
    );

    expect(pressed(/aria-label="Written for"[^]*?<\/div>/.exec(team)?.[0] ?? '')).toBe('Team');
  });

  it('keeps the heading switch the only group called View', () => {
    expect(body([project(1, 'Alpha')]).match(/aria-label="View"/g)).toHaveLength(1);
  });

  it('draws a Share menu and no Download PDF', () => {
    const html = body([project(1, 'Alpha')]);

    expect(html).toContain('Share');
    expect(html).toContain('role="status"');
    expect(html).not.toContain('Download PDF');
  });
});

describe('the masthead follows the period', () => {
  const period = (covering: 'start' | '4w' | '2w') =>
    text(
      renderToStaticMarkup(
        <MemoryRouter>
          <AmbitionReportBody projects={[project(1, 'Alpha')]} isScoped={false} now={NOW} covering={covering} onView={() => {}} />
        </MemoryRouter>,
      ),
    );

  it.each([
    ['2w', 'Covering 16 – 29 November 2026'],
    ['4w', 'Covering 2 – 29 November 2026'],
    ['start', 'Covering each ambition since it started'],
  ] as const)('reads %s as %s', (covering, words) => {
    expect(period(covering)).toContain(`|29 November 2026|${words}|`);
  });
});

describe('the foot of the report', () => {
  /* The least a lane and the figures are drawn from; the read is the server's,
     and its `readAt` is the moment the line names. */
  const READ = new Date(2026, 0, 15, 9, 2);
  const read = (ambitions = 1, readAt = READ.toISOString()): AmbitionReport =>
    ({
      to: NOW.toISOString(),
      readAt,
      ambitions: Array.from(
        { length: ambitions },
        (_, i) =>
          ({
            progress: {
              key: `HA-${i + 1}`,
              title: 'Pay by card',
              startedAt: null,
              deliveries: [],
              period: { delivered: [], epics: [], stories: [] },
              now: { likely: null, reason: 'too-early', needs: 3 },
              atStart: { likely: null },
              moved: null,
              summary: '',
              openEpics: [],
              capabilities: [],
            },
            finishedOn: null,
            capabilities: { total: 1, holds: 0, inFlight: 0, waitsOnPerson: 0, notStarted: 1 },
            budget: { budgetUsd: null, spentUsd: 0, unpricedSessions: 0, spent: false },
          }) as unknown as AmbitionReport['ambitions'][number],
      ),
      totals: {
        capabilities: { total: 1, holds: 0, inFlight: 0, waitsOnPerson: 0, notStarted: 1 },
        deliveredInPeriod: 0,
        openEpics: 1,
        shippedEpics: 0,
        shippedStories: 0,
        next: null,
        spentUsd: 0,
        budgetUsd: 0,
        withoutBudget: 0,
        unpricedSessions: 0,
      },
      summary: null,
    }) as AmbitionReport;

  const foot = (report: AmbitionReport | null, reader: 'client' | 'team' = 'client', reportError: string | null = null) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <AmbitionReportBody
          projects={[project(1, 'Alpha')]}
          isScoped={false}
          now={NOW}
          reader={reader}
          report={report}
          reportError={reportError}
          onView={() => {}}
        />
      </MemoryRouter>,
    );

  it('ends the sheet with the heading, three terms, when the board was read and who prepared it', () => {
    const html = foot(read());

    expect(html).toContain('aria-label="How to read this report"');
    expect(text(html)).toContain(
      '|How to read this report|Delivered.|A capability is delivered when',
    );
    const section = /<section class="hatch-ambition-report-definitions"[^]*?<\/section>/.exec(html)?.[0] ?? '';
    expect(section.match(/<dt>/g)).toHaveLength(3);
    expect(text(section)).toContain('|Board read on 15 January at 09:02.|Prepared with Hatch|');
    expect(section).toContain(`<time dateTime="${READ.toISOString()}">`);
    expect(html.endsWith(`${section}</article></div>`)).toBe(true);
  });

  it('reads in plain words for the client, and names no verdict', () => {
    const section = text(foot(read(), 'client'));

    expect(section).toContain('|Delivered.|');
    expect(section).toContain('|Likely done.|');
    expect(section).toContain('|Sooner or later.|');
    expect(section).not.toContain('newest verdict');
    expect(section).not.toContain('|Holds.|');
  });

  it('reads in the board words for the team', () => {
    const section = text(foot(read(), 'team'));

    expect(section).toContain("|Holds.|A capability holds when its newest verdict is &quot;holds&quot;");
    expect(section).toContain('|Likely done.|');
    expect(section).toContain('|Sooner or later.|');
    expect(section).not.toContain('|Delivered.|');
  });

  it('comes after the lanes', () => {
    const html = foot(read());

    expect(html.indexOf('hatch-ambition-report-definitions')).toBeGreaterThan(html.indexOf('hatch-ambition-lanes'));
  });

  it('is not drawn while the read is on its way', () => {
    expect(foot(null)).not.toContain('hatch-ambition-report-definitions');
  });

  it('is not drawn after the read failed', () => {
    expect(foot(null, 'client', 'boom')).not.toContain('How to read this report');
  });

  it('is not drawn with no ambition counted', () => {
    expect(foot(read(0))).not.toContain('How to read this report');
  });

  it('draws no read line for a moment it cannot read, and still says who prepared it', () => {
    const section = text(foot(read(1, 'not a time')));

    expect(section).not.toContain('Board read on');
    expect(section).toContain('|Prepared with Hatch|');
  });
});
