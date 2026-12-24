/* The bar's ornaments as data: the colours they name, the room holiday.css gives each picture, and the ids two
   bars must not share. No DOM here: HolidayOrnamentTests in Hatch.Api.Tests/E2e lays the bar out. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { LOOKS, ornamentNodes, type SvgNode } from '@hatch/ui/holiday';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../../../../packages/ui/src/theme/holiday/holiday.css', import.meta.url), 'utf8').replace(
  /\/\*[\s\S]*?\*\//g,
  '',
);

const declared = new Set([...css.matchAll(/(--holiday-[\w-]+)\s*:/g)].map((match) => match[1]));

const all = (node: SvgNode): SvgNode[] => [node, ...(node.children ?? []).flatMap(all)];

const drawn = (id: string, uid: string) => {
  const { texture, picture } = ornamentNodes(LOOKS.find((look) => look.id === id)!.ornament!, uid);
  return [...(texture ? all(texture) : []), ...all(picture)];
};

const dressed = LOOKS.filter((look) => look.ornament).map((look) => look.id);

it('dresses the bar in all ten full looks, with no texture on New Year\'s Day', () => {
  expect(dressed).toEqual([
    'christmas-eve',
    'christmas-day',
    'new-years-eve',
    'new-years-day',
    'valentines-day',
    'st-patricks-day',
    'easter',
    'independence-day',
    'halloween',
    'thanksgiving',
  ]);
  expect(LOOKS.filter((look) => look.ornament && !look.ornament.texture).map((look) => look.id)).toEqual(['new-years-day']);
});

describe.each(dressed)('the %s ornament', (id) => {
  const { width } = LOOKS.find((look) => look.id === id)!.ornament!;

  it('names only tokens holiday.css declares, and no colour of its own', () => {
    const written = JSON.stringify(drawn(id, 'a'));
    const named = [...written.matchAll(/var\((--[\w-]+)\)/g)].map((match) => match[1]);
    expect(named.length).toBeGreaterThan(0);
    for (const token of named) expect(declared, token).toContain(token);
    expect(written).not.toMatch(/#[0-9a-f]{3,8}\b|rgba?\(|hsla?\(|data:/i);
    for (const node of drawn(id, 'a')) {
      for (const colour of ['fill', 'stroke', 'stop-color']) {
        if (node.attrs[colour]) expect(node.attrs[colour]).toMatch(/^(none|url\(#.+\))$/);
      }
    }
  });

  it('shows its picture where the room holds it and 16px more', () => {
    const rule = new RegExp(
      `@container hatch-room \\(min-width: ${width + 16}px\\) \\{\\s*:root\\[data-holiday='${id}'\\] \\.hatch-topbar__picture \\{\\s*display: block;`,
    );
    expect(css).toMatch(rule);
  });

  it('shares no id between two bars, and every reference resolves', () => {
    const ids = (uid: string) => drawn(id, uid).flatMap((node) => node.attrs['id'] ?? []);
    expect(ids('a').filter((one) => ids('b').includes(one))).toEqual([]);
    const referred = [...JSON.stringify(drawn(id, 'a')).matchAll(/url\(#([^)]+)\)/g)].map((match) => match[1]);
    for (const one of referred) expect(ids('a')).toContain(one);
  });
});
