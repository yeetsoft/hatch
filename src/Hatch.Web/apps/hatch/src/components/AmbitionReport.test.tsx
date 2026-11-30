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
    expect(html.match(/aria-pressed=/g)).toHaveLength(2);
    expect(pressed(html)).toBe('Report');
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
