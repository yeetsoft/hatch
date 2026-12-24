/* The tab icon in a holiday look. Plain Node, with `document` stubbed: the drawing is read as text, and the
   swap through applyLook, which is what dresses the tab on a page. */
import { applyLook, LOOKS, tabIconSvg } from '@hatch/ui/holiday';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { HATCH_MARK_GRADIENT } from '../../../../packages/ui/src/brand/hatchMark';

/** Every tag closes, in order, and no attribute value carries a raw `<`. */
function assertBalanced(svg: string) {
  const open: string[] = [];
  const rest = svg.replace(/<(\/?)([a-zA-Z][\w-]*)(?:\s+[\w:-]+="[^"<]*")*\s*(\/?)>/g, (_, closing, tag, self) => {
    if (closing) expect(open.pop()).toBe(tag);
    else if (!self) open.push(tag);
    return '';
  });
  expect(rest).toBe('');
  expect(open).toEqual([]);
}

afterEach(() => vi.unstubAllGlobals());

describe('tabIconSvg', () => {
  it.each(LOOKS.map((look) => [look.id, look.egg] as const))('draws %s as a document of its own', (_, egg) => {
    const svg = tabIconSvg(egg, () => '#123456');

    assertBalanced(svg);
    expect(svg.startsWith('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">')).toBe(true);
    expect(svg).not.toContain('var(');
    // A look with a shell of its own keeps it in the tab; the rest take the house blue.
    for (const colour of egg.shell ? ['#123456'] : HATCH_MARK_GRADIENT) expect(svg).toContain(`stop-color:${colour}`);
    if (egg.shell) for (const colour of HATCH_MARK_GRADIENT) expect(svg).not.toContain(`stop-color:${colour}`);
    expect(svg).toContain('fill="url(#tab)" transform="translate(13 19) scale(0.74)"');
  });

  it('keeps the blue egg for Thanksgiving, and the look\'s own shell for July 4 and Halloween', () => {
    const asked = (id: string) => {
      const tokens: string[] = [];
      tabIconSvg(LOOKS.find((look) => look.id === id)!.egg, (token) => (tokens.push(token), '#123456'));
      return tokens;
    };
    expect(tabIconSvg(LOOKS.find((look) => look.id === 'thanksgiving')!.egg, () => '#123456')).toContain(`stop-color:${HATCH_MARK_GRADIENT[0]}`);
    expect(asked('halloween')).toContain('--holiday-pumpkin-deep');
    expect(asked('independence-day')).toContain('--holiday-egg-from');
    expect(asked('thanksgiving')).not.toContain('--holiday-egg-from');
  });

  it('keeps every feather of the turkey inside the tab icon\'s box', () => {
    const svg = tabIconSvg(LOOKS.find((look) => look.id === 'thanksgiving')!.egg, () => '#123456');
    expect(svg).toContain('rotate(-50 50 62)');
    expect(svg).toContain('rotate(50 50 62)');
    expect(svg).not.toContain('rotate(64 50 62)');
  });

  it('asks for each token the costume names', () => {
    const asked: string[] = [];
    tabIconSvg(LOOKS[0].egg, (token) => (asked.push(token), 'red'));

    expect(asked).toContain('--holiday-red');
    expect(asked).not.toContain('--holiday-egg-from');
  });
});

const HOUSE = '/favicon.svg';

/** A page whose <head> holds the icon link, or not, and no theme-color meta until one is written. */
function stubPage({ icon = true } = {}) {
  const linkAttrs = new Map<string, string>([['href', HOUSE]]);
  const link = {
    getAttribute: (name: string) => linkAttrs.get(name) ?? null,
    setAttribute: (name: string, value: string) => void linkAttrs.set(name, value),
  };
  const rootAttrs = new Map<string, string>();
  let meta: Record<string, string> | null = null;
  const element = {
    setAttribute: (name: string, value: string) => void (meta ??= {}, (meta[name] = value)),
    remove: () => void (meta = null),
  };
  vi.stubGlobal('document', {
    documentElement: {
      getAttribute: (name: string) => rootAttrs.get(name) ?? null,
      hasAttribute: (name: string) => rootAttrs.has(name),
      setAttribute: (name: string, value: string) => void rootAttrs.set(name, value),
      removeAttribute: (name: string) => void rootAttrs.delete(name),
    },
    head: {
      querySelector: (selector: string) => {
        if (selector.startsWith('link')) return icon ? link : null;
        return meta ? element : null;
      },
      prepend: () => {},
    },
    createElement: () => element,
  });
  vi.stubGlobal('window', { matchMedia: () => ({ matches: false }) });
  vi.stubGlobal('getComputedStyle', () => ({ getPropertyValue: () => '#0b1d4d' }));
  return {
    href: () => linkAttrs.get('href')!,
    attributes: () => [...linkAttrs.keys()],
    themeColor: () => meta?.['content'] ?? null,
  };
}

describe('the tab, as the look goes on and off', () => {
  it("swaps the icon for the costumed egg and puts the page's own back", () => {
    const page = stubPage();

    applyLook('christmas-eve');
    const eve = page.href();
    expect(eve.startsWith('data:image/svg+xml,')).toBe(true);
    expect(decodeURIComponent(eve)).toContain('scale(0.74)');

    applyLook('new-years-day');
    expect(page.href()).not.toBe(eve);

    applyLook(null);
    expect(page.href()).toBe(HOUSE);
    expect(page.themeColor()).toBeNull();
  });

  it('leaves the icon alone for a look with no costume, and still colours the status bar', () => {
    const page = stubPage();

    applyLook('a-look-with-no-costume');

    expect(page.href()).toBe(HOUSE);
    expect(page.attributes()).toEqual(['href']);
    expect(page.themeColor()).toBe('#0b1d4d');
  });

  const quiet = LOOKS.filter((look) => look.emblem).map((look) => look.id);

  it('has the seven quiet looks to try', () => expect(quiet).toHaveLength(7));

  it.each(quiet)('keeps the house icon for %s, and still colours the status bar', (id) => {
    const page = stubPage();

    applyLook(id);

    expect(page.href()).toBe(HOUSE);
    expect(page.attributes()).toEqual(['href']);
    expect(page.themeColor()).toBe('#0b1d4d');
  });

  it("puts the page's own icon back when a dressed tab turns quiet", () => {
    const page = stubPage();

    applyLook('christmas-eve');
    applyLook('mlk-day');

    expect(page.href()).toBe(HOUSE);
  });

  it.each(LOOKS.filter((look) => !look.emblem).map((look) => look.id))('dresses the icon for %s', (id) => {
    const page = stubPage();

    applyLook(id);

    expect(page.href().startsWith('data:image/svg+xml,')).toBe(true);
  });

  it('does nothing to the icon where the page has no link', () => {
    const page = stubPage({ icon: false });

    expect(() => applyLook('christmas-eve')).not.toThrow();
    expect(page.href()).toBe(HOUSE);
    expect(page.themeColor()).toBe('#0b1d4d');
  });
});
