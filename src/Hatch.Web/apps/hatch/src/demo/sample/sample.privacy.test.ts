/* Nothing real may be in the demo's sample. This reads every string in it,
   object keys included, once its times are resolved, and fails on anything that
   could point at a real person, machine or account: an email address, a key, a
   link or host, an IP address, or a path on somebody's disk.

   The only places a sample may point are the reserved example domains:
   `example.com`, `example.org`, `example.net`, and anything ending `.example`
   or `.test`. The rules are checked against bad strings too, so a rule that
   quietly stopped matching would fail here and not let a leak through. */

import { describe, expect, it } from 'vitest';
import { resolveSample, sample } from './index';
import { allStrings } from './walk';

/** Whether a host sits at a reserved example domain, or beneath one. */
function isReserved(host: string): boolean {
  const name = host.toLowerCase().replace(/\.$/, '');
  return (
    /(^|\.)example\.(com|org|net)$/.test(name) || name.endsWith('.example') || name === 'example' || name.endsWith('.test') || name === 'test'
  );
}

const EMAIL = /[A-Za-z0-9._%+-]+@([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)/g;
const URL_AUTHORITY = /\b[A-Za-z][A-Za-z0-9+.-]*:\/\/([^\s/?#"'<>)\]]+)/g;
const BARE_HOST = /\b((?:[a-z0-9-]+\.)+(?:com|org|net|io|dev|app|ai|co))\b/gi;
const IP_ADDRESS = /\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b/;
const LOCAL_PATH = /\/Users\/|\/home\/|(?:^|[^A-Za-z0-9])[A-Za-z]:[\\/]/;

/** What is wrong with one string, as a list of short reasons; empty means clean. */
function leaks(text: string): string[] {
  const found: string[] = [];
  for (const match of text.matchAll(EMAIL)) {
    if (!isReserved(match[1])) found.push(`email at ${match[1]}`);
  }
  if (text.includes('hatch_ak_')) found.push('an API key');
  for (const match of text.matchAll(URL_AUTHORITY)) {
    // Strip any user:password@ in front, and any :port behind.
    const host = match[1].replace(/^.*@/, '').replace(/:\d*$/, '');
    if (!isReserved(host)) found.push(`link to ${host}`);
  }
  for (const match of text.matchAll(BARE_HOST)) {
    if (!isReserved(match[1])) found.push(`host ${match[1]}`);
  }
  if (IP_ADDRESS.test(text)) found.push('an IP address');
  if (LOCAL_PATH.test(text)) found.push('a local file path');
  return found;
}

describe('the sample', () => {
  const strings = allStrings(resolveSample(sample, new Date('2031-03-14T09:30:00Z')));

  it('is a long walk, so a clean result means something', () => {
    expect(strings.length).toBeGreaterThan(1000);
  });

  it('points only at reserved example domains, holds no key, address or path', () => {
    const bad = strings.map((text) => ({ text, found: leaks(text) })).filter((row) => row.found.length > 0);
    expect(bad).toEqual([]);
  });

  it('does link to the example domains, so the rule is exercised', () => {
    expect(strings.some((text) => text.includes('https://forge.example.com/'))).toBe(true);
    expect(strings.some((text) => /@example\.(com|org|net)$/.test(text))).toBe(true);
  });
});

describe('the rules', () => {
  it.each([
    ['an email outside the reserved domains', 'write to ada@gmail.com'],
    ['an email at a lookalike of an example domain', 'write to ada@notexample.com'],
    ['an API key', 'the key is hatch_ak_0123456789'],
    ['a link outside the reserved domains', 'see https://github.com/some/repo'],
    ['a link with a login in it', 'clone https://someone:secret@forge.invalid-host.io/repo'],
    ['a link at a lookalike of an example domain', 'see https://example.com.evil.dev/x'],
    ['a bare .com host', 'open forge.corp.com/path'],
    ['a bare .org host', 'open site.org'],
    ['a bare .net host', 'open site.net'],
    ['a bare .io host', 'open build.io'],
    ['a bare .dev host', 'open build.dev'],
    ['a bare .app host', 'open order.app'],
    ['a bare .ai host', 'open order.ai'],
    ['a bare .co host', 'open order.co'],
    ['an IP address', 'it answers on 10.0.12.7'],
    ['a macOS home path', 'built in /Users/somebody/Repos/app'],
    ['a Linux home path', 'built in /home/somebody/app'],
    ['a drive path', 'built in C:\\work\\app'],
    ['a drive path with slashes', 'built in D:/work/app'],
  ])('fails on %s', (_name, text) => {
    expect(leaks(text).length).toBeGreaterThan(0);
  });

  it('finds a leak in an object key as well as in a value', () => {
    const keyed = allStrings({ 'ada@gmail.com': 1, nested: [{ 'https://github.com/x': 2 }] });
    expect(keyed.filter((text) => leaks(text).length > 0)).toEqual(['ada@gmail.com', 'https://github.com/x']);
  });

  it.each([
    'write to ada@example.com',
    'write to cass@example.org, or dev@example.net',
    'write to someone@mail.example',
    'write to someone@host.test',
    'see https://forge.example.com/comet-cafe/app/pull/12',
    'see http://localhost.test:8080/x',
    'clone forge.example.com/comet-cafe/app',
    'Linux:/srv/comet-cafe/app',
    'Mac:/srv/comet-cafe/laptop',
    'The total is 10.35 and the menu has 3.45 drinks.',
    'Branch cafe-4-table-codes, sha 3fa9b21.',
  ])('lets %s through', (text) => {
    expect(leaks(text)).toEqual([]);
  });
});
