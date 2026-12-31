import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { ReportsPage } from './ReportsPage';

describe('ReportsPage', () => {
  it('lists the Timeline report with what it answers and a link to it', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReportsPage />
      </MemoryRouter>,
    );

    expect(html).toContain('Reports');
    expect(html).toContain('Timeline');
    expect(html).toContain('When each epic, and each work ticket with children, was in flight, and how long its work sat in each column.');
    expect(html).toContain('href="/reports/timeline"');
  });

  it('lists the Cumulative flow report with what it answers and a link to it', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReportsPage />
      </MemoryRouter>,
    );

    expect(html).toContain('Cumulative flow');
    expect(html).toContain('How much work sat in each column over time, and where it is piling up.');
    expect(html).toContain('href="/reports/cumulative-flow"');
  });

  it('lists the Changelog report with what it answers and a link to it', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReportsPage />
      </MemoryRouter>,
    );

    expect(html).toContain('Changelog');
    expect(html).toContain('What landed in each day, week or month, at the level a stakeholder reads.');
    expect(html).toContain('href="/reports/changelog"');
  });

  it('lists the Consumption report with what it answers and a link to it', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReportsPage />
      </MemoryRouter>,
    );

    expect(html).toContain('Consumption');
    expect(html).toContain(
      'What each epic, and each work ticket with children, consumed - tokens, notional dollars and runner time - and how that is trending.',
    );
    expect(html).toContain('href="/reports/consumption"');
  });

  it('lists the Activity report with what it answers and a link to it', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReportsPage />
      </MemoryRouter>,
    );

    expect(html).toContain('Activity');
    expect(html).toContain('What one person or key did, issue by issue, over a range.');
    expect(html).toContain('href="/reports/activity"');
  });

  it('lists the Rework report with what it answers and a link to it', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReportsPage />
      </MemoryRouter>,
    );

    expect(html).toContain('Rework');
    expect(html).toContain('How much work came back, per project, beside the window before.');
    expect(html).toContain('href="/reports/rework"');
  });

  it('lists the Decisions owed report with what it answers and a link to it', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReportsPage />
      </MemoryRouter>,
    );

    expect(html).toContain('Decisions owed');
    expect(html).toContain('How many decisions waited on a person, how long the oldest waited, and who answered.');
    expect(html).toContain('href="/reports/decisions"');
  });

  it('lists the WIP report with what it answers and a link to it', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReportsPage />
      </MemoryRouter>,
    );

    expect(html).toContain('WIP');
    expect(html).toContain('How full each slice was, how much was exempt, and how many runners sat idle.');
    expect(html).toContain('href="/reports/wip"');
  });

  it('lists the Where the time went report with what it answers and a link to it', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReportsPage />
      </MemoryRouter>,
    );

    expect(html).toContain('Where the time went');
    expect(html).toContain('How finished tickets&#x27; time split between work and each kind of waiting.');
    expect(html).toContain('href="/reports/time-split"');
  });
});
