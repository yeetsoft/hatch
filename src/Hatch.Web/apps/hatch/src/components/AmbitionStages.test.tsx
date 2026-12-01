import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { AmbitionStages } from './AmbitionStages';
import type { AmbitionProgress, AmbitionProgressCapability } from '../types';

/* No DOM runner: the columns are rendered from props, so which cards stand in
   them and what they say are checked as text. What a tooltip says is
   lib/capabilityStages' test; that it opens, and how the columns look, are the
   driver case's. */

const capability = (position: number, over: Partial<AmbitionProgressCapability> = {}): AmbitionProgressCapability => ({
  id: position * 10,
  position,
  shortName: `Part ${position}`,
  statement: `Part ${position} works`,
  stage: 'not_started',
  state: 'not-started',
  waitsOnPerson: false,
  epicKeys: [],
  ...over,
});

const progress = {
  openEpics: [{ key: 'AER-7', title: 'A form for orders' }],
  capabilities: [
    capability(1, { stage: 'delivered', state: 'delivered' }),
    capability(2),
    capability(3, { stage: 'building', state: 'waiting', epicKeys: ['AER-7'] }),
    capability(4),
  ],
} as unknown as AmbitionProgress;

const html = renderToStaticMarkup(<AmbitionStages progress={progress} />);

const count = (source: string, what: string) => source.split(what).length - 1;

const headings = (source: string) =>
  [...source.matchAll(/<h3[^>]*>(.*?)<\/h3>/g)].map((m) => m[1].replace(/<[^>]*>/g, ''));

describe('AmbitionStages', () => {
  it('heads five columns, each with how many stand in it', () => {
    expect(headings(html)).toEqual(['Not started 2', 'Planned 0', 'Building 1', 'In review 0', 'Delivered 1']);
  });

  it('says so in a column with none, which is drawn all the same', () => {
    expect(count(html, 'No capabilities')).toBe(2);
    expect(count(html, '<ul')).toBe(3);
  });

  it('labels each list by its heading', () => {
    const labels = [...html.matchAll(/<ul[^>]*aria-labelledby="([^"]+)"/g)].map((m) => m[1]);

    expect(labels).toHaveLength(3);
    for (const id of labels) expect(html).toContain(`id="${id}"`);
  });

  it('draws each card in its column with its number in a dot and its short name', () => {
    const dots = [...html.matchAll(/class="hatch-capability-dot hatch-capability-dot--([a-z-]+)">(\d+)</g)];

    expect(dots.map((m) => [m[2], m[1]])).toEqual([
      ['2', 'not-started'],
      ['4', 'not-started'],
      ['3', 'waiting'],
      ['1', 'holds'],
    ]);
    expect(html.indexOf('Part 2')).toBeLessThan(html.indexOf('Part 4'));
  });

  it('lets each card take focus, and leaves the dot without a role or a stop of its own', () => {
    expect(count(html, 'tabindex="0"')).toBe(4);
    expect(html).not.toContain('role="img"');
  });

  it('turns a waiting card amber and says it waits', () => {
    expect(count(html, 'hatch-capability-card--waiting')).toBe(1);
    expect(count(html, 'Waiting on a decision')).toBe(1);
  });

  it('speaks the board’s words to the team', () => {
    const team = renderToStaticMarkup(<AmbitionStages progress={progress} reader="team" />);

    expect(headings(team)).toEqual(['Not started 2', 'Carved 0', 'In flight 1', 'In review 0', 'Holds 1']);
    expect(team).toContain('Waiting on a person');
  });

  it('draws no issue key to a client, anywhere in the columns', () => {
    expect(html).not.toMatch(/[A-Z]+-\d+/);
  });

  it('draws no issue key to the team either: the key is in a tooltip, which opens on hover', () => {
    const team = renderToStaticMarkup(<AmbitionStages progress={progress} reader="team" />);

    expect(team).not.toMatch(/[A-Z]+-\d+/);
  });
});
