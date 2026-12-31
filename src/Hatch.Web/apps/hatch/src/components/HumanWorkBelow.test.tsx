import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { HumanWorkBelow } from './HumanWorkBelow';
import type { IssueCard } from '../types';

const cardOf = (n: number) => ({ key: `AER-${n}`, title: `Person task ${n}` }) as IssueCard;
const cards = (n: number) => Array.from({ length: n }, (_, i) => cardOf(i + 10));

const render = (list: IssueCard[]) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <HumanWorkBelow cards={list} moreTo="/issues/AER-1" />
    </MemoryRouter>,
  );

const rows = (html: string) => html.split('<li').length - 1;

describe('HumanWorkBelow', () => {
  it('draws nothing for an empty list', () => {
    expect(render([])).toBe('');
  });

  it('draws a row for each card with the glyph, link and title', () => {
    const html = render(cards(2));
    expect(html).toContain('Human work ready below');
    expect(html).toContain('href="/issues/AER-10"');
    expect(html).toContain('href="/issues/AER-11"');
    expect(html).toContain('Person task 10');
    expect(html).toContain('◆');
    expect(rows(html)).toBe(2);
  });

  it('draws five rows and no "more" for five', () => {
    const html = render(cards(5));
    expect(rows(html)).toBe(5);
    expect(html).not.toContain('more');
  });

  it('folds six into five rows and "and 1 more"', () => {
    const html = render(cards(6));
    expect(rows(html)).toBe(6);
    expect(html).toContain('and 1 more');
    expect(html).toContain('href="/issues/AER-1"');
    expect(html).not.toContain('AER-15"');
  });

  it('counts seven as "and 2 more"', () => {
    expect(render(cards(7))).toContain('and 2 more');
  });
});
