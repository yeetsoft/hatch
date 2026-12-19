/* The Assistant page's rules write no type size, radius, colour or space by
   hand: each one reads a token from packages/ui/src/tokens.css. There is no
   DOM in this runner to draw them in, so App.css is read as text, as
   ambitionTokensCss.test.ts reads it. Rules are found by prefix. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

interface Rule {
  selector: string;
  declarations: Array<[string, string]>;
}

function parse(body: string): Array<[string, string]> {
  const out: Array<[string, string]> = [];
  for (const statement of body.split(';')) {
    const colon = statement.indexOf(':');
    if (colon === -1) continue;
    out.push([statement.slice(0, colon).trim(), statement.slice(colon + 1).trim().replace(/\s+/g, ' ')]);
  }
  return out;
}

const rules: Rule[] = [...css.matchAll(/([^{}@;]+)\{([^{}]*)\}/g)]
  .filter(([, selectors]) => /\.hatch-assistant(?![\w])/.test(selectors))
  .map(([, selectors, body]) => ({ selector: selectors.trim(), declarations: parse(body) }));

/** A value with its `var(...)` groups taken out, so what is left is what was written by hand. */
const withoutVars = (value: string): string => value.replace(/var\([^)]*\)/g, '').trim();

/** Every `var(--x)` in a value, as the names `--x`. */
const varsIn = (value: string): string[] => [...value.matchAll(/var\(\s*(--[\w-]+)/g)].map((m) => m[1]);

const parts = (value: string): string[] => value.split(' ').filter(Boolean);

const COLOUR_PROPERTIES = new Set([
  'color',
  'background',
  'background-color',
  'border',
  'border-top',
  'border-right',
  'border-bottom',
  'border-left',
  'border-color',
  'fill',
  'stroke',
]);
const RADIUS_PROPERTIES = new Set([
  'border-radius',
  'border-top-left-radius',
  'border-top-right-radius',
  'border-bottom-left-radius',
  'border-bottom-right-radius',
]);
const SPACE_PROPERTIES = /^(?:margin|padding)(?:-(?:top|right|bottom|left|inline|block)(?:-(?:start|end))?)?$|^(?:gap|row-gap|column-gap)$/;

/** True when the declaration writes something by hand that a token covers. */
function offends(property: string, value: string): boolean {
  if (property === 'font-size') {
    return !/^var\(--t-[\w-]+\)$/.test(value);
  }
  if (RADIUS_PROPERTIES.has(property)) {
    // `--r` itself is the ladder's first rung, the one for a card-sized surface.
    return !parts(value).every((p) => /^var\(--r(?:-[\w-]+)?\)$/.test(p) || p === '50%' || p === '0');
  }
  if (SPACE_PROPERTIES.test(property)) {
    return !parts(value).every((p) => /^var\(--sp-[\w-]+\)$/.test(p) || p === '0' || p === 'auto');
  }
  if (COLOUR_PROPERTIES.has(property)) {
    const left = withoutVars(value)
      .replace(/\b(?:inherit|currentColor|transparent|none|solid|dashed|dotted)\b/gi, '')
      .replace(/\b\d+px\b/g, '')
      .trim();
    // A colour token is any other custom property; the size ladders are not colours.
    const wrongToken = varsIn(value).some((name) => /^--(?:t|r|sp)-/.test(name));
    return left !== '' || wrongToken;
  }
  return false;
}

const failures: Array<{ property: string; text: string }> = [];
for (const { selector, declarations } of rules) {
  for (const [property, value] of declarations) {
    if (offends(property, value)) failures.push({ property, text: `${selector} { ${property}: ${value} }` });
  }
}

const failuresFor = (test: (property: string) => boolean): string[] =>
  failures.filter((f) => test(f.property)).map((f) => f.text);

describe("the Assistant page's stylesheet", () => {
  it('has rules to read', () => {
    expect(rules.length).toBeGreaterThan(30);
  });

  it('sets every type size from the type ladder', () => {
    expect(failuresFor((p) => p === 'font-size')).toEqual([]);
  });

  it('sets every radius from the radius ladder', () => {
    expect(failuresFor((p) => RADIUS_PROPERTIES.has(p))).toEqual([]);
  });

  it('sets every colour from a token', () => {
    expect(failuresFor((p) => COLOUR_PROPERTIES.has(p))).toEqual([]);
  });

  it('sets every margin, padding and gap from the space ladder, or the reading column', () => {
    /* The log and the box centre on a 720px column, which is a width and not a space. */
    const COLUMN = 'max(var(--sp-';
    expect(failuresFor((p) => SPACE_PROPERTIES.test(p)).filter((text) => !text.includes(COLUMN))).toEqual([]);
  });
});
