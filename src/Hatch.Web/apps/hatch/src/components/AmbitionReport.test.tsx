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

  it('draws a Share menu and the status Copy link speaks in', () => {
    const html = body([project(1, 'Alpha')]);

    expect(html).toContain('Share');
    expect(html).toContain('hatch-ambition-report-share__status" role="status"');
  });
});

describe('Download PDF', () => {
  const HREF = '/api/ambitions/report.pdf?projectId=1&from=start&offsetMinutes=0&written=client';
  const draw = (pdfHref: string = HREF) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <AmbitionReportBody projects={[project(1, 'Alpha')]} isScoped={false} now={NOW} pdfHref={pdfHref} onView={() => {}} />
      </MemoryRouter>,
    );
  const links = (html: string) => [...html.matchAll(/<a [^>]*hatch-ambition-report-pdf[^>]*>[^<]*<\/a>/g)].map((m) => m[0]);
  const hrefOf = (anchor: string) => /href="([^"]*)"/.exec(anchor)?.[1].replace(/&amp;/g, '&');

  it('is two presses, one in the Share menu and one in the toolbar\'s last place, with one address', () => {
    const html = draw();
    const found = links(html);

    expect(found).toHaveLength(2);
    expect(found.map(hrefOf)).toEqual([HREF, HREF]);
    expect(found.every((anchor) => anchor.includes(' download=""') && anchor.endsWith('>Download PDF</a>'))).toBe(true);
    expect(html.indexOf('>Copy link<')).toBeLessThan(html.indexOf(found[0]));
    expect(html.indexOf('>Share')).toBeLessThan(html.indexOf(found[1]));
    expect(html.indexOf(found[1])).toBeLessThan(html.indexOf('hatch-ambition-report-sheet'));
    expect(found[0]).not.toContain('--toolbar');
    expect(found[1]).toContain('--toolbar');
  });

  it('changes the address of both with what it is made from', () => {
    const other = '/api/ambitions/report.pdf?from=start&offsetMinutes=0&written=team';

    expect(links(draw(other)).map(hrefOf)).toEqual([other, other]);
  });

  it('is idle, with no refusal shown, where nothing has been pressed', () => {
    const html = draw();

    expect(html).not.toContain('Preparing');
    expect(html).not.toContain('aria-disabled');
    expect(html).toContain('hatch-ambition-report-download__refusal" role="status"></span>');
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

describe('a report that names its dates', () => {
  const THEN = new Date(2027, 0, 30, 12, 0);
  const PERIOD = { from: new Date(2027, 0, 2), to: new Date(2027, 0, 15) };

  const named = (over: { reader?: 'client' | 'team'; period?: { from: Date | null; to: Date } } = {}) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <AmbitionReportBody
          projects={[project(1, 'Alpha')]}
          isScoped={false}
          now={THEN}
          covering="dates"
          period={over.period ?? PERIOD}
          datesName="2 – 15 January"
          words="in these two weeks"
          reader={over.reader}
          onView={() => {}}
        />
      </MemoryRouter>,
    );

  it('draws the period as a fourth choice, the one chosen', () => {
    const html = named();

    expect(html).toContain('<option value="dates" selected="">2 – 15 January</option>');
    expect(html.indexOf('value="start"')).toBeLessThan(html.indexOf('value="dates"'));
  });

  it('draws no fourth choice where the address names no dates', () => {
    expect(body([project(1, 'Alpha')])).not.toContain('value="dates"');
  });

  it('dates the masthead with the day the period ended in, and names the period', () => {
    expect(text(named())).toContain('|Progress report|Alpha|15 January 2027|Covering 2 – 15 January 2027|');
    expect(named()).toContain('dateTime="2027-01-15"');
  });

  it('says in one line that it is a past period, and which parts are as they stand today', () => {
    const line = /<p class="hatch-ambition-report-past[^>]*>([^<]*)<\/p>/.exec(named())?.[1] ?? '';

    expect(line).toContain('This report covers a past period.');
    expect(line).toContain('as they stand today');
    expect(line).not.toContain('spend');
    expect(/hatch-ambition-report-past[^>]*>([^<]*)</.exec(named({ reader: 'team' }))?.[1]).toContain('the spend');
    expect(named().indexOf('hatch-ambition-report-toolbar')).toBeLessThan(named().indexOf('hatch-ambition-report-past'));
  });

  it('draws no such line, and today, where the period ends today', () => {
    const html = named({ period: { from: new Date(2027, 0, 17), to: new Date(2027, 0, 30) } });

    expect(html).not.toContain('hatch-ambition-report-past');
    expect(text(html)).toContain('|30 January 2027|Covering 17 – 30 January 2027|');
    expect(body([project(1, 'Alpha')])).not.toContain('hatch-ambition-report-past');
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
      comingUp: [],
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

describe("the team's note", () => {
  const WRITTEN = new Date(2026, 10, 25, 9, 0).toISOString();

  const withNote = (projectKey: string, note: string | null = 'We are close.\nSecond line.'): AmbitionReport['ambitions'][number] =>
    ({
      progress: {
        key: `${projectKey}-1`,
        projectKey,
        title: 'Pay by card',
        startedAt: null,
        deliveries: [],
        now: { likely: null, reason: 'too-early', needs: 3 },
        atStart: { likely: null },
        moved: null,
        summary: '',
        openEpics: [],
        capabilities: [],
        period: { delivered: [], epics: [], stories: [] },
        projectNote: note === null ? null : { note, writtenBy: 'Ana', writtenAt: WRITTEN },
      },
      finishedOn: null,
      capabilities: { total: 1, holds: 0, inFlight: 0, waitsOnPerson: 0, notStarted: 1 },
      budget: { budgetUsd: null, spentUsd: 0, unpricedSessions: 0, spent: false },
    }) as unknown as AmbitionReport['ambitions'][number];

  const read = (...ambitions: AmbitionReport['ambitions']): AmbitionReport =>
    ({
      to: NOW.toISOString(),
      readAt: NOW.toISOString(),
      ambitions,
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
      comingUp: [],
      summary: { client: 'All is well.', team: 'All is well, team.' },
    }) as AmbitionReport;

  const draw = (
    report: AmbitionReport | null,
    reader: 'client' | 'team',
    { projects = [project(1, 'Alpha')], canEdit = true }: { projects?: Project[]; canEdit?: boolean } = {},
  ) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <AmbitionReportBody
          projects={projects}
          isScoped={projects.length === 1}
          now={NOW}
          reader={reader}
          report={report}
          canEdit={canEdit}
          onView={() => {}}
        />
      </MemoryRouter>,
    );

  const block = (html: string) => /<section class="hatch-ambition-report-note"[^]*?<\/section>/.exec(html)?.[0] ?? '';

  it('is a block headed A note from the team, between the summary and the figures', () => {
    for (const reader of ['client', 'team'] as const) {
      const html = draw(read(withNote('ALP')), reader);

      expect(block(html)).toContain('<h3 class="hatch-ambition-report-note__heading">A note from the team');
      expect(html.indexOf('hatch-ambition-report-summary')).toBeLessThan(html.indexOf('hatch-ambition-report-note'));
      expect(html.indexOf('hatch-ambition-report-note')).toBeLessThan(html.indexOf('hatch-ambition-report-figures'));
    }
  });

  it('holds the words as text, the line break left for the stylesheet to keep', () => {
    const html = block(draw(read(withNote('ALP')), 'client'));

    expect(html).toContain('<p class="hatch-ambition-report-note__text">We are close.\nSecond line.</p>');
  });

  it('draws markdown and HTML as the characters it was given', () => {
    const html = block(draw(read(withNote('ALP', '<b>bold</b> & **more** [x](y)')), 'client'));

    expect(html).toContain('&lt;b&gt;bold&lt;/b&gt; &amp; **more** [x](y)');
    expect(html).not.toContain('<b>');
  });

  it('is absent where no row carries a note, in both views', () => {
    for (const reader of ['client', 'team'] as const) {
      expect(draw(read(withNote('ALP', null)), reader)).not.toContain('hatch-ambition-report-note"');
    }
  });

  it('is absent while the read is on its way', () => {
    expect(draw(null, 'client')).not.toContain('hatch-ambition-report-note"');
  });

  it('draws once for three ambitions of one project', () => {
    const html = draw(read(withNote('ALP'), withNote('ALP'), withNote('ALP')), 'client');

    expect(html.match(/<section class="hatch-ambition-report-note"/g)).toHaveLength(1);
  });

  it('says who wrote it and on which day to the team, and not to the client', () => {
    expect(draw(read(withNote('ALP')), 'team')).toContain('Written by Ana on 25 November');
    const client = draw(read(withNote('ALP')), 'client');
    expect(client).not.toContain('Written by');
    expect(client).not.toContain('Ana');
  });

  it('offers Edit note on the block to the team, and not to the client', () => {
    expect(block(draw(read(withNote('ALP')), 'team'))).toContain('>Edit note<');
    expect(draw(read(withNote('ALP')), 'client')).not.toContain('Edit note');
  });

  it('offers Edit note to no key, in either view, with or without a note', () => {
    for (const reader of ['client', 'team'] as const) {
      expect(draw(read(withNote('ALP')), reader, { canEdit: false })).not.toContain('Edit note');
      expect(draw(read(withNote('ALP', null)), reader, { canEdit: false })).not.toContain('Edit note');
    }
    /* A key still reads the note. */
    expect(draw(read(withNote('ALP')), 'team', { canEdit: false })).toContain('We are close.');
  });

  it('offers Edit note alone on its line where there is no note, to the team only', () => {
    const html = draw(read(withNote('ALP', null)), 'team');

    expect(html).toContain('<div class="hatch-ambition-report-note__alone"><button');
    expect(html).toContain('>Edit note<');
    expect(html).not.toContain('<section class="hatch-ambition-report-note"');
    expect(draw(read(withNote('ALP', null)), 'client')).not.toContain('Edit note');
  });

  it('offers no Edit note where the report has no ambition, with one project or several', () => {
    for (const projects of [[project(1, 'Alpha')], [project(1, 'Alpha'), project(2, 'Beta')]]) {
      expect(draw(read(), 'team', { projects })).not.toContain('Edit note');
    }
  });

  it('draws one block for each project with a note, under its name', () => {
    const projects = [project(1, 'Alpha'), project(2, 'Beta'), project(3, 'Gamma')];
    const html = draw(read(withNote('ALP'), withNote('BET', 'Beta words.'), withNote('GAM', null)), 'client', { projects });

    expect(html.match(/<section class="hatch-ambition-report-note"/g)).toHaveLength(2);
    expect(text(html)).toContain('|A note from the team| · Alpha|');
    expect(text(html)).toContain('|A note from the team| · Beta|');
    expect(text(html)).not.toContain('· Gamma');
  });

  it('names no project on the block where the report is of one', () => {
    expect(draw(read(withNote('ALP')), 'client')).not.toContain('hatch-ambition-report-note__project');
  });

  it('with several projects, gives each block its own Edit note and one more alone for the picker', () => {
    const projects = [project(1, 'Alpha'), project(2, 'Beta')];
    const html = draw(read(withNote('ALP')), 'team', { projects });

    expect(html).toContain('aria-label="Edit note for Alpha"');
    expect(html).toContain('hatch-ambition-report-note__alone');
  });
});
