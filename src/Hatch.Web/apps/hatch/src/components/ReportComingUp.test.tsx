import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ReportComingUp } from './ReportComingUp';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionReport, AmbitionReportComing } from '../types';

/* No DOM runner: the section is rendered from props and read as markup. How it
   looks, and that nothing scrolls sideways, is the driver case's. */

const coming = (over: Partial<AmbitionReportComing> = {}): AmbitionReportComing => ({
  key: 'HA-40',
  projectKey: 'HA',
  title: 'Pay by card',
  stage: 'ready',
  capabilities: 9,
  summary: 'Members pay at the till.',
  ...over,
});

const read = (...list: AmbitionReportComing[]) => ({ comingUp: list }) as unknown as AmbitionReport;

const drawn = (report: AmbitionReport | null, reader: Reader = 'client', scopeKeys: string[] = []) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ReportComingUp report={report} reader={reader} scopeKeys={scopeKeys} />
    </MemoryRouter>,
  );

const text = (html: string) => html.replace(/<[^>]*>/g, '|').replace(/\|+/g, '|');

const BOTH = read(
  coming(),
  coming({ key: 'HA-41', title: 'Gift aid', capabilities: 1, summary: '' }),
  coming({ key: 'HA-42', title: 'Rotas', stage: 'shaping', capabilities: 0, summary: 'Teams see who serves.' }),
  coming({ key: 'HA-43', title: 'Reports', stage: 'shaping', capabilities: 3, summary: 'Leaders read a page.' }),
);

describe('the section', () => {
  it('is headed Coming up and labelled by that heading', () => {
    const html = drawn(BOTH);
    const id = /aria-labelledby="([^"]+)"/.exec(html)?.[1];

    expect(html).toContain(`<h3 class="hatch-ambition-coming__heading" id="${id}">Coming up</h3>`);
  });

  it('draws nothing for no report, nothing coming, or a read that has not arrived', () => {
    expect(drawn(null)).toBe('');
    expect(drawn(read())).toBe('');
  });

  it('draws a heading and a list for each run', () => {
    const html = drawn(BOTH);

    expect(html.match(/<h4 /g)).toHaveLength(2);
    expect(html.match(/<ul /g)).toHaveLength(2);
  });

  it('draws a run alone, with no heading for the other', () => {
    expect(text(drawn(read(coming())))).not.toContain('Being shaped');
    expect(text(drawn(read(coming({ stage: 'shaping' }))))).not.toContain('Ready to start');
  });
});

describe('for the client', () => {
  const words = text(drawn(BOTH));

  it('heads the runs Ready to start and Being shaped, and shows no key', () => {
    expect(words).toContain('|Ready to start|');
    expect(words).toContain('|Being shaped|');
    expect(words).not.toContain('HA-4');
  });

  it('says the count, singular and plural, and the first sentence', () => {
    expect(words).toContain('|Pay by card| · 9 capabilities|Members pay at the till.|');
    expect(words).toContain('|Gift aid| · 1 capability|');
  });

  it('gives a shaping ambition a count only where it has capabilities', () => {
    expect(words).toContain('|Rotas|Teams see who serves.|');
    expect(words).toContain('|Reports| · 3 capabilities|Leaders read a page.|');
  });

  it('draws no paragraph for an empty summary', () => {
    const html = drawn(read(coming({ summary: '' })));

    expect(html).not.toContain('hatch-ambition-coming__summary');
  });
});

describe('for the team', () => {
  const html = drawn(BOTH, 'team');

  it('heads the runs Ready and Shaping, with the key beside each title', () => {
    const words = text(html);

    expect(words).toContain('|Ready|');
    expect(words).toContain('|Shaping|');
    expect(html).toContain('<span class="hatch-ambition-lane__key"> HA-40</span>');
    expect(html).toContain('<span class="hatch-ambition-lane__key"> HA-42</span>');
  });
});

describe('the link', () => {
  it('goes to the ambition’s own page, in both views', () => {
    for (const reader of ['client', 'team'] as const) {
      expect(drawn(read(coming()), reader)).toContain('href="/issues/HA-40"');
    }
  });

  it('keeps the tab’s scope', () => {
    expect(drawn(read(coming()), 'client', ['HA', 'OPS'])).toContain('href="/issues/HA-40?scope=HA,OPS"');
  });
});
