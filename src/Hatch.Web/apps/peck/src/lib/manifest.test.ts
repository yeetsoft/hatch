/// <reference types="node" />
import { existsSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import sharp from 'sharp';
import { PECK_ICON_TILE } from '@hatch/ui/peckMark';

const manifest = JSON.parse(
  readFileSync(new URL('../../public/manifest.webmanifest', import.meta.url), 'utf8'),
);

async function expectPng(src: string, size: number) {
  // The build does not rewrite the manifest, so its paths carry the mount.
  expect(src.startsWith('/peck/'), `${src} is not under /peck/`).toBe(true);
  const path = fileURLToPath(new URL(`../../public/${src.slice('/peck/'.length)}`, import.meta.url));
  expect(existsSync(path), `${src} does not exist at ${path}`).toBe(true);

  const metadata = await sharp(path).metadata();
  expect(metadata.format, `${src} format`).toBe('png');
  expect([metadata.width, metadata.height], `${src} size`).toEqual([size, size]);
}

describe('manifest.webmanifest', () => {
  it('declares exactly these fields and icons', () => {
    expect(manifest).toStrictEqual({
      name: 'Peck',
      short_name: 'Peck',
      id: '/peck/',
      start_url: '/peck/',
      scope: '/peck/',
      display: 'standalone',
      theme_color: '#ff5a1f',
      background_color: '#faf7f2',
      icons: [
        { src: '/peck/icons/icon-192.png', sizes: '192x192', type: 'image/png', purpose: 'any' },
        { src: '/peck/icons/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'any' },
        { src: '/peck/icons/icon-512-maskable.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
      ],
    });
  });

  it("takes its theme_color from the icon's tile", () => {
    expect(manifest.theme_color).toBe(PECK_ICON_TILE);
  });

  it('names icons that exist on disk at their declared size', async () => {
    for (const icon of manifest.icons as Array<{ src: string; sizes: string }>) {
      await expectPng(icon.src, Number(icon.sizes.split('x')[0]));
    }
  });

  it('has the Apple touch icon beside them, at 180', async () => {
    await expectPng('/peck/icons/apple-touch-icon.png', 180);
  });
});
