import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { HumanWorkStrip } from './HumanWorkStrip';
import type { HumanWorkState, IssueCard, Parked, Status } from '../types';

/* No DOM runner here, so this reads the markup: what the strip says and in
   what order. How it looks is the browser case's (HumanWorkStripTests). */

const state = (over: Partial<HumanWorkState> = {}): HumanWorkState => ({
  ready: false,
  startsAt: null,
  waitsOn: [],
  waitsOnFrom: null,
  waitsOnBeyondScope: false,
  ...over,
});

const parked = (pause: Parked['pause'], from: string | null = null): Parked => ({
  pause,
  from,
  since: '2027-01-01T00:00:00Z',
  by: null,
});

const status = (over: Partial<Status> = {}): Status =>
  ({ id: 1, name: 'To Do', color: '#3b82f6', isTerminal: false, isDeferred: false, ...over }) as Status;

const waited = (key: string, over: Partial<IssueCard> = {}): IssueCard =>
  ({ key, projectKey: 'CAFE', type: 'story', title: `Title of ${key}`, statusId: 1, humanWorkState: null, ...over }) as IssueCard;

type Subject = Parameters<typeof HumanWorkStrip>[0]['subject'];

const subject = (humanWorkState: HumanWorkState | null, rest: Partial<IssueCard> = {}) =>
  ({ key: 'CAFE-41', humanWorkState, ...rest }) as Subject;

const draw = (
  s: Subject,
  rest: Partial<Parameters<typeof HumanWorkStrip>[0]> = {},
): string =>
  renderToStaticMarkup(
    <MemoryRouter>
      <HumanWorkStrip subject={s} statuses={[status()]} {...rest} />
    </MemoryRouter>,
  );

const cardsOf = (...cards: IssueCard[]) => new Map(cards.map((c) => [c.key, c]));

describe('HumanWorkStrip, ready', () => {
  const ready = subject(state({ ready: true }));

  it.each([
    [[], 'It waits on no other ticket.'],
    [['CAFE-6'], 'The ticket it waits on is done.'],
    [['CAFE-6', 'CAFE-9', 'CAFE-12'], 'All 3 tickets it waits on are done.'],
  ])('says why, for %j', (dependsOnKeys, why) => {
    const html = draw(ready, { dependsOnKeys });
    expect(html).toContain('hatch-humanstate--ready');
    expect(html).toContain('aria-label="Human work: ready"');
    expect(html).toContain('Ready');
    expect(html).toContain('A person can do this now. No runner picks it up.');
    expect(html).toContain(`<p class="hatch-humanstate-why">${why}</p>`);
    expect(html).not.toContain('Depends on');
  });

  it('leaves the why out until the dependencies are known', () => {
    const html = draw(ready);
    expect(html).toContain('A person can do this now.');
    expect(html).not.toContain('hatch-humanstate-why');
  });
});

describe('HumanWorkStrip, blocked', () => {
  it.each([
    [parked('own'), 'Paused: a person set this aside.'],
    [parked('project'), 'Paused: its project is paused.'],
    [parked('ancestor'), 'Paused: a ticket above this is paused.'],
  ])('says each pause in its words: %o', (pause, words) => {
    const html = draw(subject(state(), { parked: pause }));
    expect(html).toContain('hatch-humanstate--blocked');
    expect(html).toContain('aria-label="Human work: blocked"');
    expect(html).toContain(words);
    expect(html).not.toContain('Depends on');
  });

  it('says a start date', () => {
    const html = draw(subject(state({ startsAt: '2027-01-15' })));
    expect(html).toContain('Starts on 15 Jan 2027.');
    expect(html).not.toContain('hatch-progress-list');
  });

  it("says its own waits, with the link to the Depends on section and a row for each ticket", () => {
    const html = draw(subject(state({ waitsOn: ['CAFE-6', 'CAFE-9'] })), {
      cards: cardsOf(waited('CAFE-6'), waited('CAFE-9', { type: 'task' })),
    });
    expect(html).toContain('Waits on 2 tickets that are not done.');
    expect(html).toContain('href="#depends-on"');
    expect(html).toContain('href="/issues/CAFE-6"');
    expect(html).toContain('Title of CAFE-9');
    expect(html).toContain('To Do');
    expect(html.indexOf('Depends on')).toBeLessThan(html.indexOf('hatch-progress-list'));
    expect(html.split('hatch-progress-row')).toHaveLength(3);
  });

  it('draws a key alone where its card is not in hand', () => {
    const html = draw(subject(state({ waitsOn: ['CAFE-6'] })));
    expect(html).toContain('href="/issues/CAFE-6"');
    expect(html).not.toContain('hatch-type-badge');
  });

  it("names an ancestor's waits and links the ancestor, not the Depends on section", () => {
    const html = draw(subject(state({ waitsOn: ['CAFE-12'], waitsOnFrom: 'CAFE-2' })), {
      cards: cardsOf(waited('CAFE-12', { type: 'epic' })),
    });
    expect(html).toContain('href="/issues/CAFE-2"');
    expect(html).toContain('above this waits on 1 ticket that is not done.');
    expect(html).not.toContain('Depends on');
    expect(html).not.toContain('#depends-on');
  });

  it('names no ancestor the reader cannot see, and does not link its own Depends on section for it', () => {
    const html = draw(
      subject(state({ waitsOn: ['CAFE-12'] }), { fromBeyondScope: ['humanWorkWaitsOn'] }),
    );
    expect(html).toContain('A ticket above this waits on 1 ticket that is not done.');
    expect(html).not.toContain('#depends-on');
  });

  it('says a pause and the waits in the rule\u2019s order, then the withheld row last', () => {
    const html = draw(
      subject(state({ waitsOn: ['CAFE-9'], waitsOnBeyondScope: true }), { parked: parked('ancestor', 'CAFE-2') }),
      { cards: cardsOf(waited('CAFE-9')) },
    );
    const at = (needle: string) => html.indexOf(needle);
    expect(at('Paused:')).toBeLessThan(at('Waits on 1 ticket'));
    expect(at('Waits on 1 ticket')).toBeLessThan(at('CAFE-9'));
    expect(at('CAFE-9')).toBeLessThan(at('Waits on an issue in a project outside your scope'));
    expect(html).toContain('<li class="hatch-progress-row hatch-humanstate-beyond">Waits on an issue in a project outside your scope</li>');
    expect(html).toContain('href="/issues/CAFE-2"');
    expect(html).toContain('href="#depends-on"');
  });

  it('says the withheld ticket alone, with no row', () => {
    const html = draw(subject(state({ waitsOnBeyondScope: true })));
    expect(html).toContain('Waits on an issue in a project outside your scope');
    expect(html).not.toContain('hatch-progress-list');
    expect(html).not.toContain('<li');
  });

  it('marks a waited-on ticket that is itself ready human work', () => {
    const html = draw(subject(state({ waitsOn: ['CAFE-42', 'CAFE-6'] })), {
      cards: cardsOf(
        waited('CAFE-42', { humanWorkState: state({ ready: true }) }),
        waited('CAFE-6', { humanWorkState: state({ waitsOn: ['CAFE-1'] }) }),
      ),
    });
    expect(html.split('human work · ready')).toHaveLength(2);
    expect(html.indexOf('human work · ready')).toBeLessThan(html.indexOf('CAFE-6'));
  });

  it('never carries the Depends on section\u2019s own withheld class', () => {
    const html = draw(subject(state({ waitsOn: ['CAFE-9'], waitsOnBeyondScope: true })));
    expect(html).not.toContain('hatch-depends-beyond');
  });
});

describe('HumanWorkStrip, elsewhere', () => {
  it.each([null, undefined])('draws nothing for a %s state', (humanWorkState) => {
    expect(draw(subject(humanWorkState as null, { parked: parked('own') }))).toBe('');
  });

  it('draws one size down in the peek, with no Depends on link to go to', () => {
    const html = draw(subject(state({ waitsOn: ['CAFE-6'] })), { compact: true });
    expect(html).toContain('hatch-humanstate--compact');
    expect(html).not.toContain('Depends on');
    expect(draw(subject(state({ ready: true })), { compact: false })).not.toContain('--compact');
  });
});
