/* The Pitches page's refusal to widen a phone and its thumb-sized calls are in
   App.css, and there is no DOM in this runner to draw them in - so they are
   read as text, the way ballotCss.test.ts reads it. The browser look is the
   ticket's. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

function parse(body: string): Record<string, string> {
  const props: Record<string, string> = {};
  for (const statement of body.split(';')) {
    const colon = statement.indexOf(':');
    if (colon === -1) continue;
    props[statement.slice(0, colon).trim()] = statement.slice(colon + 1).trim().replace(/\s+/g, ' ');
  }
  return props;
}

/** The declarations of the rules whose selector list names exactly `selector`,
    merged, later winning - outside any at-rule. */
function declarationsOf(selector: string): Record<string, string> {
  const props: Record<string, string> = {};
  for (const [, selectors, body] of css.matchAll(/(?<=^|[;}])\s*([^{};@]+)\{([^{}]*)\}/g)) {
    if (!selectors.split(',').some((s) => s.trim() === selector)) continue;
    Object.assign(props, parse(body));
  }
  return props;
}

describe('the pitches stylesheet', () => {
  it.each([
    '.hatch-pitch-card',
    '.hatch-pitch-row',
    '.hatch-pitch-card > *',
    '.hatch-pitch-calls',
    '.hatch-pitch-reason',
    '.hatch-pitch-body',
    '.hatch-pitch-decided',
  ])('lets %s shrink below its content', (selector) => {
    expect(declarationsOf(selector)['min-width']).toBe('0');
  });

  it.each(['.hatch-pitch-card', '.hatch-pitch-row', '.hatch-pitch-title', '.hatch-pitch-body', '.hatch-pitch-outside', '.hatch-pitch-verdicts', '.hatch-pitch-links'])(
    'wraps a long unbroken token in %s',
    (selector) => {
      expect(declarationsOf(selector)['overflow-wrap']).toBe('anywhere');
    },
  );

  it('keeps the line breaks of an outside pitch, which is plain text', () => {
    expect(declarationsOf('.hatch-pitch-plain')['white-space']).toBe('pre-wrap');
  });

  it('wraps the agents line and makes it thumb-sized', () => {
    expect(declarationsOf('.hatch-pitch-agents')['overflow-wrap']).toBe('anywhere');
    expect(declarationsOf('.hatch-pitch-agents')['min-height']).toBe('44px');
  });

  it('makes each pitch link thumb-sized', () => {
    expect(declarationsOf('.hatch-pitch-links a')['min-height']).toBe('44px');
  });

  it('lets the switches wrap, and makes their buttons thumb-sized on a phone', () => {
    expect(declarationsOf('.hatch-pitch-switch')['flex-wrap']).toBe('wrap');
    const phone = /@media \(max-width: 30rem\)\s*\{([\s\S]*?)\n\}/.exec(
      readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, ''),
    );
    expect(phone?.[1]).toContain('.hatch-pitch-switch button');
    expect(phone?.[1]).toContain('min-height: 44px');
  });

  it('makes each call at least thumb-sized', () => {
    expect(declarationsOf('.hatch-pitch-buttons > *')['min-height']).toBe('44px');
  });

  it('stacks the calls on a phone', () => {
    const phone = /@media \(max-width: 30rem\)\s*\{([\s\S]*?)\n\}/.exec(readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, ''));
    expect(phone?.[1]).toContain('.hatch-pitch-buttons');
    expect(phone?.[1]).toContain('flex-direction: column');
  });
});
