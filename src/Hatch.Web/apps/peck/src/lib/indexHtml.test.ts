/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const html = readFileSync(new URL('../../index.html', import.meta.url), 'utf8');

/* The addresses are written from the root: the build puts /peck in front. */
const lines = {
  'links the favicon': '<link rel="icon" type="image/svg+xml" href="/favicon.svg" />',
  'links the manifest, with credentials':
    '<link rel="manifest" href="/manifest.webmanifest" crossorigin="use-credentials">',
  'links the Apple touch icon': '<link rel="apple-touch-icon" href="/icons/apple-touch-icon.png">',
  'is installable as an app': '<meta name="mobile-web-app-capable" content="yes">',
  'is installable as an app on iOS': '<meta name="apple-mobile-web-app-capable" content="yes">',
  'offers iOS the name Peck': '<meta name="apple-mobile-web-app-title" content="Peck">',
  'leaves the iOS status bar its default': '<meta name="apple-mobile-web-app-status-bar-style" content="default">',
  'colours the bar orange on a light device':
    '<meta name="theme-color" media="(prefers-color-scheme: light)" content="#ff5a1f">',
  'colours the bar dark on a dark device':
    '<meta name="theme-color" media="(prefers-color-scheme: dark)" content="#1e1b17">',
};

describe('index.html', () => {
  for (const [what, line] of Object.entries(lines)) {
    it(what, () => {
      expect(html).toContain(line);
    });
  }
});
