import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AmbitionReportBody } from './AmbitionReport';
import { AmbitionsPage } from '../pages/AmbitionsPage';
import type { Project } from '../types';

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
