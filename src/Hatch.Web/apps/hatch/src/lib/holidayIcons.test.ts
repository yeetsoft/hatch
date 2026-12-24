/* The flow icons every winter look wears on its column heads: three each, and nothing in them but the column's own
   colour. A hex or a token here would paint a column in a colour that is not its own. */
import { LOOKS, iconsOf, type SvgNode } from '@hatch/ui/holiday';
import { describe, expect, it } from 'vitest';

const ROLES = ['waiting', 'inFlight', 'delivered'] as const;
const WINTER = ['christmas-eve', 'christmas-day', 'new-years-eve', 'new-years-day'] as const;

const walk = (nodes: SvgNode[]): SvgNode[] => nodes.flatMap((node) => [node, ...walk(node.children ?? [])]);

describe('the flow icons', () => {
  it.each(WINTER)('%s has three non-empty icons', (id) => {
    const icons = iconsOf(id);

    expect(icons).toBeDefined();
    for (const role of ROLES) expect(icons?.[role].length).toBeGreaterThan(0);
  });

  it.each(WINTER)('%s paints nothing but currentColor or none', (id) => {
    const icons = iconsOf(id)!;
    for (const role of ROLES) {
      for (const node of walk(icons[role])) {
        expect(node.style).toBeUndefined();
        for (const key of ['fill', 'stroke']) {
          const value = node.attrs[key];
          if (value !== undefined) expect(['currentColor', 'none']).toContain(value);
        }
      }
    }
  });

  it('wears one set for the two Christmas days and another for the two New Year days', () => {
    expect(iconsOf('christmas-eve')).toEqual(iconsOf('christmas-day'));
    expect(iconsOf('new-years-eve')).toEqual(iconsOf('new-years-day'));
    expect(iconsOf('christmas-eve')?.inFlight).not.toBe(iconsOf('new-years-eve')?.inFlight);
  });

  it('is nothing for a quiet look, which keeps the column dots', () => {
    for (const look of LOOKS.filter((l) => !WINTER.includes(l.id as (typeof WINTER)[number]))) expect(iconsOf(look.id)).toBeUndefined();
  });

  it('is nothing for an id with no look', () => {
    expect(iconsOf('arbor-day')).toBeUndefined();
  });
});
