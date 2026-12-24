/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { applyChoice, applyPalette, applyThemeColor, refreshThemeColor, themeColorFor } from '@hatch/ui';

// Mirrors tokens.test.ts's declarationsOf rather than importing it, to keep
// per-file independence.
const css = readFileSync(new URL('../../../../packages/ui/src/tokens.css', import.meta.url), 'utf8').replace(
  /\/\*[\s\S]*?\*\//g,
  '',
);

function declarationsOf(selectorPattern: RegExp): Record<string, string> {
  const match = selectorPattern.exec(css);
  if (!match) throw new Error(`No match for ${selectorPattern}`);
  const body = match[1];
  const props: Record<string, string> = {};
  for (const statement of body.split(';')) {
    const trimmed = statement.trim();
    if (!trimmed) continue;
    const colon = trimmed.indexOf(':');
    if (colon === -1) continue;
    const prop = trimmed.slice(0, colon).trim();
    const value = trimmed.slice(colon + 1).trim().replace(/\s+/g, ' ');
    props[prop] = value;
  }
  return props;
}

const light = declarationsOf(/:root\s*\{([^}]*)\}/);
const darkAttr = declarationsOf(/:root\[data-theme=['"]dark['"]\]\s*\{([^}]*)\}/);

afterEach(() => vi.unstubAllGlobals());

describe('themeColorFor', () => {
  it('matches tokens.css for light', () => {
    expect(themeColorFor('light')).toBe(light['--chrome']);
  });

  it('matches tokens.css for dark', () => {
    expect(themeColorFor('dark')).toBe(darkAttr['--chrome']);
  });
});

describe('applyThemeColor', () => {
  /* This workspace's tests run in plain Node (no jsdom) - document itself is
     absent. No stub: the same no-DOM-at-all case viewport.test.ts exercises
     for matchesPhone. */
  it('does not throw where document is absent', () => {
    expect(() => applyThemeColor('light')).not.toThrow();
  });
});

/** A document stubbed with just what applyThemeColor and applyChoice use. */
function stubDocument() {
  let override: { attrs: Record<string, string> } | null = null;
  const root = {
    attrs: {} as Record<string, string | undefined>,
    setAttribute(name: string, value: string) {
      this.attrs[name] = value;
    },
    removeAttribute(name: string) {
      delete this.attrs[name];
    },
  };
  const meta = {
    attrs: {} as Record<string, string>,
    setAttribute(name: string, value: string) {
      this.attrs[name] = value;
    },
    remove() {
      override = null;
    },
  };
  const document = {
    documentElement: root,
    head: {
      querySelector: () => (override ? meta : null),
      prepend: () => {
        override = { attrs: meta.attrs };
      },
    },
    createElement: () => meta,
  };
  vi.stubGlobal('document', document);
  return { root, meta, overridden: () => override !== null };
}

describe('applyChoice', () => {
  it('sets data-theme and an override meta together for light', () => {
    const { root, meta, overridden } = stubDocument();

    applyChoice('light');

    expect(root.attrs['data-theme']).toBe('light');
    expect(overridden()).toBe(true);
    expect(meta.attrs['content']).toBe(light['--chrome']);
    expect(meta.attrs['name']).toBe('theme-color');
  });

  it('sets data-theme and an override meta together for dark', () => {
    const { root, meta, overridden } = stubDocument();

    applyChoice('dark');

    expect(root.attrs['data-theme']).toBe('dark');
    expect(overridden()).toBe(true);
    expect(meta.attrs['content']).toBe(darkAttr['--chrome']);
  });

  it('clears data-theme and leaves no override meta for auto', () => {
    const { root, overridden } = stubDocument();

    applyChoice('light');
    applyChoice('auto');

    expect(root.attrs['data-theme']).toBeUndefined();
    expect(overridden()).toBe(false);
  });
});

/** A page in a holiday look: `chrome` is the --chrome the stylesheet would compute while data-holiday is on. */
function stubLook(chrome: { value: string }, { dark = false } = {}) {
  const attrs = new Map<string, string>([['data-holiday', 'christmas-eve']]);
  const elements: { tag: string; attrs: Record<string, string>; textContent: string; remove(): void }[] = [];
  const create = (tag: string) => {
    const element = {
      tag,
      attrs: {} as Record<string, string>,
      textContent: '',
      setAttribute(name: string, value: string) {
        this.attrs[name] = value;
      },
      remove() {
        elements.splice(elements.indexOf(element), 1);
      },
    };
    return element;
  };
  const meta = () => elements.find((element) => element.tag === 'meta');
  vi.stubGlobal('document', {
    documentElement: {
      getAttribute: (name: string) => attrs.get(name) ?? null,
      hasAttribute: (name: string) => attrs.has(name),
      setAttribute: (name: string, value: string) => void attrs.set(name, value),
      removeAttribute: (name: string) => void attrs.delete(name),
    },
    head: {
      querySelector: (selector: string) => elements.find((element) => selector.startsWith(`${element.tag}[`)) ?? null,
      prepend: (element: ReturnType<typeof create>) => void elements.unshift(element),
      appendChild: (element: ReturnType<typeof create>) => void elements.push(element),
    },
    createElement: create,
  });
  vi.stubGlobal('window', { matchMedia: () => ({ matches: dark }) });
  vi.stubGlobal('getComputedStyle', () => ({ getPropertyValue: () => (attrs.has('data-holiday') ? ` ${chrome.value}` : '') }));
  return { attrs, content: () => meta()?.attrs['content'] ?? null };
}

describe('in a holiday look', () => {
  /* The palette is module state, so it is taken off while the stubs still stand. */
  afterEach(() => {
    stubLook({ value: '' });
    applyPalette(null);
  });

  it("answers the look's computed --chrome, light and dark", () => {
    const chrome = { value: '#0b1d4d' };
    stubLook(chrome);

    expect(themeColorFor('light')).toBe('#0b1d4d');
    chrome.value = '#07122f';
    expect(themeColorFor('dark')).toBe('#07122f');
  });

  it("wins over a palette, and the palette's colour comes back after", () => {
    const { attrs, content } = stubLook({ value: '#0b1d4d' });

    applyPalette('hx1-M2aZzDNm');
    applyChoice('light');
    expect(content()).toBe('#0b1d4d');

    attrs.delete('data-holiday');
    refreshThemeColor();
    expect(content()).toBe(themeColorFor('light'));
    expect(content()).not.toBe(light['--chrome']);
    expect(content()).not.toBe('#0b1d4d');
  });

  it('keeps the override meta in Auto with no palette, and hands it back when the look goes', () => {
    const { attrs, content } = stubLook({ value: '#07122f' }, { dark: true });

    applyChoice('auto');
    expect(content()).toBe('#07122f');

    attrs.delete('data-holiday');
    refreshThemeColor();
    expect(content()).toBeNull();
  });
});
