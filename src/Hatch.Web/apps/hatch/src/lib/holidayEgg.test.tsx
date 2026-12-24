/* The bar's egg in costume: what <HatchMark> draws under a holiday look, and
   that standalone/topbar.ts draws the same shapes. No jsdom here, so the
   standalone half runs against a stubbed document. */
import { renderToStaticMarkup } from 'react-dom/server';
import { HatchMark, ThemeProvider, TopBar } from '@hatch/ui';
import { HATCH_MARK_BODY, HATCH_MARK_CAP } from '../../../../packages/ui/src/brand/hatchMark';
import { createTopBar } from '@hatch/ui/standalone/topbar';
import { eggOf, emblemOf, HolidayContext, lookIds, ornamentOf } from '@hatch/ui/holiday';
import { afterEach, describe, expect, it, vi } from 'vitest';

const worn = (holiday: string | null, gradient: boolean | 'bar' = 'bar') =>
  renderToStaticMarkup(
    <HolidayContext.Provider value={holiday}>
      <HatchMark gradient={gradient} />
    </HolidayContext.Provider>,
  );

const paths = (html: string) => [...html.matchAll(/<path d="([^"]+)"/g)].map((match) => match[1]);

/** The looks with a costume of their own. A quiet look has the plain egg and an emblem: holidayQuiet.test.ts. */
const costumed = lookIds().filter((id) => !emblemOf(id));

/** Every path and circle in the markup, as its tag and where it is drawn. */
const shapes = (html: string) => [...html.matchAll(/<(path|circle) (?:d|cx)="([^"]+)"/g)].map((match) => `${match[1]} ${match[2]}`);

/** The least of a document that createTopBar with no theme control touches. */
interface Stub {
  tag: string;
  attrs: Record<string, string>;
  children: Stub[];
}

function stubDocument(holiday: string | null) {
  const element = (tag: string) => {
    const made: Stub & Record<string, unknown> = {
      tag,
      attrs: {},
      children: [],
      setAttribute: (name: string, value: string) => void (made.attrs[name] = value),
      append: (...children: Stub[]) => void made.children.push(...children),
      appendChild: (child: Stub) => void made.children.push(child),
    };
    return made;
  };
  vi.stubGlobal('document', {
    documentElement: { getAttribute: (name: string) => (name === 'data-holiday' ? holiday : null) },
    createElement: element,
    createElementNS: (_: string, tag: string) => element(tag),
  });
}

const all = (node: Stub): Stub[] => [node, ...node.children.flatMap(all)];

function standaloneMark(): Stub {
  const bar = createTopBar({ appName: 'x', theme: 'light' }) as unknown as Stub;
  return all(bar).find((node) => node.attrs['class'] === 'hatch-mark--bar')!;
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('the egg in costume', () => {
  const plain = renderToStaticMarkup(<HatchMark gradient="bar" />);

  it('wears nothing with no provider, or a look nobody has a file for', () => {
    expect(paths(plain)).toEqual([HATCH_MARK_CAP, HATCH_MARK_BODY]);
    expect(plain).not.toContain('--holiday-');
    expect(plain).not.toContain('overflow');
    for (const holiday of [null, 'no-such-look']) {
      expect(paths(worn(holiday))).toEqual([HATCH_MARK_CAP, HATCH_MARK_BODY]);
      expect(worn(holiday)).not.toContain('--holiday-');
    }
  });

  it('draws a different costume for each winter look, past its own box', () => {
    const drawn = costumed.map((id) => {
      const html = worn(id);
      // A costume with a shell of its own paints the shell in it; the rest take the holiday's warm white.
      const [from, to] = eggOf(id)!.shell ?? ['var(--holiday-egg-from)', 'var(--holiday-egg-to)'];
      expect(html).toContain(`stop-color:${from}`);
      expect(html).toContain(`stop-color:${to}`);
      expect(html).toContain('overflow:visible');
      expect(html).toContain('class="hatch-mark--bar"');
      expect(html).not.toContain('--hatch-mark-');
      expect(paths(html)).toContain(HATCH_MARK_CAP);
      expect(paths(html)).toContain(HATCH_MARK_BODY);
      return paths(html).join();
    });

    expect(new Set([...drawn, paths(plain).join()]).size).toBe(drawn.length + 1);
  });

  it('gives July 4 and Halloween a shell of their own, and the rest none', () => {
    expect(eggOf('independence-day')!.shell).toEqual(['var(--holiday-egg-from)', 'var(--holiday-egg-to)']);
    expect(eggOf('halloween')!.shell).toEqual(['var(--holiday-pumpkin)', 'var(--holiday-pumpkin-deep)']);
    expect(worn('halloween')).toContain('stop-color:var(--holiday-pumpkin)');
    expect(worn('halloween')).not.toContain('stop-color:var(--holiday-egg-from)');
    for (const id of lookIds().filter((one) => !['independence-day', 'halloween'].includes(one))) expect(eggOf(id)!.shell, id).toBeUndefined();
  });

  it('draws Thanksgiving\'s feathers behind the egg, six, turned between -50 and 50 degrees', () => {
    const { under } = eggOf('thanksgiving')!;
    expect(under).toHaveLength(6);
    expect(under!.map((node) => node.attrs['transform'])).toEqual(
      [-50, -30, -10, 10, 30, 50].map((turn) => `rotate(${turn} 50 62)`),
    );
  });

  it('gives the cap and body no fill of their own, so they take the svg\'s', () => {
    for (const id of lookIds()) {
      for (const d of [HATCH_MARK_CAP, HATCH_MARK_BODY]) {
        const tag = worn(id).match(new RegExp(`<path d="${d}"[^>]*>`))![0];
        expect(tag).not.toMatch(/fill|style/);
      }
    }
  });

  it('shares no id between two eggs, and every reference resolves', () => {
    for (const id of lookIds()) {
      const html = renderToStaticMarkup(
        <HolidayContext.Provider value={id}>
          <HatchMark gradient="bar" />
          <HatchMark gradient="bar" />
        </HolidayContext.Provider>,
      );
      const ids = [...html.matchAll(/ id="([^"]+)"/g)].map((match) => match[1]);
      expect(ids.length).toBeGreaterThan(1);
      expect(new Set(ids).size).toBe(ids.length);
      for (const [, referred] of html.matchAll(/url\(#([^)]+)\)/g)) expect(ids).toContain(referred);
    }
  });

  it('leaves the sign-in egg and the plain mark bare', () => {
    for (const id of lookIds()) {
      for (const gradient of [true, false] as const) {
        const html = worn(id, gradient);
        expect(paths(html)).toEqual([HATCH_MARK_CAP, HATCH_MARK_BODY]);
        expect(html).not.toContain('--holiday-');
      }
    }
  });
});

describe('the standalone bar\'s egg', () => {
  it.each(lookIds())('draws the shapes React draws for %s', (id) => {
    stubDocument(id);
    const mark = standaloneMark();

    const drawn = all(mark).flatMap((node) =>
      node.tag === 'path' || node.tag === 'circle' ? [`${node.tag} ${node.attrs['d'] ?? node.attrs['cx']}`] : [],
    );
    expect(drawn).toEqual(shapes(worn(id)));
    expect(mark.attrs['style']).toBe('overflow:visible');
  });

  it('wears nothing with no data-holiday', () => {
    stubDocument(null);
    const mark = standaloneMark();

    expect(all(mark).flatMap((node) => (node.tag === 'path' ? [node.attrs['d']] : []))).toEqual([HATCH_MARK_CAP, HATCH_MARK_BODY]);
    expect(mark.attrs).not.toHaveProperty('style');
  });
});

describe('the standalone bar\'s ornament', () => {
  const boxes = (holiday: string | null) => {
    stubDocument(holiday);
    const bar = createTopBar({ appName: 'x', theme: 'light' }) as unknown as Stub;
    return all(bar) as (Stub & { className?: string })[];
  };
  const named = (nodes: (Stub & { className?: string })[], name: string) => nodes.filter((node) => node.className === name);
  const shapes = (node: Stub) => all(node).flatMap((one) => (one.tag === 'path' ? [one.attrs['d']] : []));

  it.each(lookIds().filter((id) => ornamentOf(id)))('draws the shapes React draws for %s', (id) => {
    const nodes = boxes(id);
    const react = renderToStaticMarkup(
      <ThemeProvider>
        <HolidayContext.Provider value={id}>
          <TopBar appName="x" />
        </HolidayContext.Provider>
      </ThemeProvider>,
    );

    const [layer] = named(nodes, 'hatch-topbar__ornament');
    const [room] = named(nodes, 'hatch-topbar__room');
    expect(layer.attrs['aria-hidden']).toBe('true');
    expect(room.attrs['aria-hidden']).toBe('true');
    const drawn = [...shapes(layer), ...shapes(room)];
    expect(drawn.length).toBeGreaterThan(0);
    for (const d of drawn) expect(react).toContain(`d="${d}"`);
  });

  it('has neither box with no data-holiday', () => {
    const nodes = boxes(null);
    expect(named(nodes, 'hatch-topbar__ornament')).toEqual([]);
    expect(named(nodes, 'hatch-topbar__room')).toEqual([]);
  });
});
