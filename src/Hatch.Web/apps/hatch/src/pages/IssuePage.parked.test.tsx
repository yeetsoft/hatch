import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ParkedLine } from '../components/ParkedMark';
import type { Issue } from '../types';

/* No DOM runner, and the whole page needs a router, a client and a dozen reads,
   so the line is drawn from an issue as the page hands it, and the page's own
   source is read for where it puts the line. The browser case
   (BoardParkingLotTests) draws the page. */
const source = readFileSync(new URL('./IssuePage.tsx', import.meta.url), 'utf8');

const issue = (parked: Issue['parked']) => ({ key: 'AER-1', projectKey: 'AER', parked }) as Pick<Issue, 'projectKey' | 'parked'>;
const since = new Date(Date.now() - 12 * 86_400_000).toISOString();

describe('the issue page, parked', () => {
  it('has a line saying why, and what brings it back, for a parked ticket', () => {
    const html = renderToStaticMarkup(<ParkedLine card={issue({ pause: 'ancestor', from: 'AER-9', since, by: null })} />);

    expect(html).toContain('hatch-parked-line');
    expect(html).toContain('Parked with AER-9, 12 days ago. Resume AER-9 to bring back everything under it');
  });

  it('has the question whole, linked, where the ticket waits for one', () => {
    const question = 'Has the payments provider approved our account and agreed the settlement terms we asked for last week?';
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ParkedLine card={issue({ pause: 'own', from: null, since, by: null, waitsFor: { issueKey: 'AER-40', body: question } })} />
      </MemoryRouter>,
    );

    expect(html).toContain(`<a href="/issues/AER-40" data-discover="true">${question}</a>`);
    expect(html).not.toContain('hatch-parked-waits-clamped');
  });

  it('has no line for a ticket that is not parked', () => {
    expect(renderToStaticMarkup(<ParkedLine card={issue(null)} />)).toBe('');
    expect(renderToStaticMarkup(<ParkedLine card={issue(undefined)} />)).toBe('');
  });

  it('draws the line right after the header, beside the subheader and not inside its paragraph', () => {
    const header = source.indexOf('<PageHeader');
    const line = source.indexOf('<ParkedLine card={issue} />');

    expect(line).toBeGreaterThan(header);
    expect(source.slice(header, line)).toMatch(/\/>\s*\{\/\*[^*]*\*\/\}\s*$/);
  });

  it('draws the split lines apart from the parked line, so a closed ticket still has them', () => {
    const lines = source.indexOf('<SplitLineageLines lineage={issue.splitLineage} />');

    expect(lines).toBeGreaterThan(source.indexOf('<ParkedLine card={issue} />'));
    expect(source.slice(source.lastIndexOf('\n', lines), lines)).not.toMatch(/issue\.parked\s*&&/);
  });
});
