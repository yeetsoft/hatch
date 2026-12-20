import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { MainMenu } from './MainMenu';

let home: string | undefined;
vi.mock('../lib/useMe', () => ({
  useMe: () => ({ me: { kind: 'person', name: 'a', role: 'user', home }, isAdmin: false }),
}));

let unseen = 0;
let held: string[] = [];
vi.mock('../lib/useUnseenReplies', () => ({ useUnseenReplies: () => unseen, useHeldRunners: () => held }));

let peckOn = false;
vi.mock('../lib/usePeck', () => ({ usePeck: () => peckOn }));

beforeEach(() => {
  home = undefined;
  unseen = 0;
  held = [];
  peckOn = false;
});

function renderAt(path: string, phone: boolean): string {
  return renderToStaticMarkup(
    <MemoryRouter initialEntries={[path]}>
      <MainMenu tone="accent" phone={phone} />
    </MemoryRouter>,
  );
}

const button = (html: string) => html.match(/<button[^>]*>[\s\S]*?<\/button>/)![0];

/** The panel's rows and headings, in the order they are drawn. */
const entries = (html: string) =>
  [...html.matchAll(/<a [^>]*>(?:<i [^>]*><\/i>)?([^<]*)<\/a>|class="hatch-menu__row-label">([^<]*)</g)].map(
    (m) => m[1] ?? `# ${m[2]}`,
  );

describe('MainMenu on a phone', () => {
  it('lists the Assistant, Search and Peck, then Track, Agents and Manage under headings, and no Docs', () => {
    peckOn = true;
    const listed = entries(renderAt('/board', true));
    expect(listed.slice(0, 5)).toEqual(['Assistant', 'Search', 'Peck', '# Track', 'Ambitions']);
    expect(listed.filter((entry) => entry.startsWith('#'))).toEqual(['# Track', '# Agents', '# Manage']);
    expect(listed.indexOf('# Agents')).toBeLessThan(listed.indexOf('Runners'));
    expect(listed.indexOf('# Manage')).toBeLessThan(listed.indexOf('Projects'));
    expect(listed).not.toContain('Docs');
  });

  it('draws Peck only while Peck is on', () => {
    expect(entries(renderAt('/board', true))).not.toContain('Peck');
  });

  it('is named Menu and unmarked while nothing waits', () => {
    const drawn = button(renderAt('/board', true));
    expect(drawn).toContain('aria-label="Menu"');
    expect(drawn).toContain('title="Menu"');
    expect(drawn).toContain('hatch-menu-button');
    expect(drawn).not.toContain('hatch-assistant-mark');
  });

  it('carries the white mark and says a reply is waiting', () => {
    unseen = 1;
    const drawn = button(renderAt('/board', true));
    expect(drawn).toContain('aria-label="Menu, a reply is waiting"');
    expect(drawn).toContain('<i class="hatch-assistant-mark" aria-hidden="true"></i>');
  });

  it('carries the amber mark for a held runner, ahead of a waiting reply', () => {
    unseen = 1;
    held = ['Nimbus'];
    const html = renderAt('/board', true);
    expect(button(html)).toContain('aria-label="Menu, a runner is held"');
    expect(button(html)).toContain('hatch-assistant-mark--held');
    expect(html).toContain('aria-label="Assistant, holding Nimbus"');
  });

  it('is lit on Search, the Assistant and a group page, and not on the board', () => {
    for (const path of ['/search', '/assistant', '/plan']) {
      expect(button(renderAt(path, true))).toContain('hatch-menu__trigger--active');
    }
    expect(button(renderAt('/board', true))).not.toContain('hatch-menu__trigger--active');
  });
});

describe('MainMenu beside the bar\'s own marks', () => {
  it('lists the three groups alone', () => {
    peckOn = true;
    const listed = entries(renderAt('/board', false));
    expect(listed.slice(0, 2)).toEqual(['# Track', 'Ambitions']);
    for (const row of ['Assistant', 'Search', 'Peck', 'Docs']) expect(listed).not.toContain(row);
  });

  it('stays plain while a reply waits or a runner is held: the Assistant mark in the bar says so', () => {
    unseen = 1;
    held = ['Nimbus'];
    const drawn = button(renderAt('/board', false));
    expect(drawn).toContain('aria-label="Menu"');
    expect(drawn).not.toContain('hatch-assistant-mark');
  });

  it('is lit on a group page, and not on Search or the Assistant', () => {
    expect(button(renderAt('/runners', false))).toContain('hatch-menu__trigger--active');
    expect(button(renderAt('/search', false))).not.toContain('hatch-menu__trigger--active');
    expect(button(renderAt('/assistant', false))).not.toContain('hatch-menu__trigger--active');
  });

  it('lists Board in the place of the home page', () => {
    home = 'ambitions';
    const listed = entries(renderAt('/board', false));
    expect(listed).toContain('Board');
    expect(listed).not.toContain('Ambitions');
  });
});
