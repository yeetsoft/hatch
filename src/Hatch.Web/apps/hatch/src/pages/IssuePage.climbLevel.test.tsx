import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { FiledForLine } from './IssuePage';
import type { Issue } from '../types';

/* No DOM runner, the same reason IssuePage.capabilities.test.tsx gives. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const draw = (fields: Partial<Issue>) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <FiledForLine issue={fields as Issue} />
    </MemoryRouter>,
  );

const climbLevel = { areaId: 7, areaName: 'Billing', level: 3, levelName: 'Proof of concept' };

describe('FiledForLine', () => {
  it('names the area and level a climb filed the issue for', () => {
    const words = draw({ climbLevel }).replace(/<[^>]+>/g, '');

    expect(words).toBe('Filed for Billing, TRL 3 (Proof of concept)');
  });

  it("links the area's name to its row on Readiness", () => {
    expect(draw({ climbLevel })).toMatch(/<a href="\/readiness\?area=7"[^>]*>Billing<\/a>/);
  });

  it('draws nothing for any other issue', () => {
    expect(draw({})).toBe('');
    expect(draw({ climbLevel: null })).toBe('');
  });
});
