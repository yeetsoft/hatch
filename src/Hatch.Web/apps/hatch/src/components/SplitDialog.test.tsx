import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { SplitDialog } from './SplitDialog';
import { todayUtc } from '../lib/parkedWords';
import type { Split } from '../lib/useSplit';
import type { SplitView } from '../lib/splitSession';
import type { SplitPlan, SplitTicket } from '../types';

const ticket = (key: string, over: Partial<SplitTicket> = {}): SplitTicket => ({
  key,
  type: 'story',
  title: `${key} title`,
  parentKey: 'AER-12',
  status: 'In Progress',
  waitsOn: null,
  ...over,
});

const plan = (over: Partial<SplitPlan> = {}): SplitPlan => ({
  key: 'AER-12',
  moves: [ticket('AER-20', { status: 'To Do' }), ticket('AER-21', { waitsOn: 'AER-20' })],
  cuts: [],
  stays: [ticket('AER-19'), ticket('AER-18', { status: 'Dreams' })],
  done: 8,
  elsewhere: [{ key: 'AER-31', title: 'Elsewhere', waitsOn: 'AER-20' }],
  waitOnEpic: [{ key: 'AER-50', title: 'Waits on the epic', waitsOn: 'AER-12' }],
  stuck: [],
  hidden: 0,
  whole: false,
  title: 'Saved cards, part 2',
  closes: 'AER-12 can close once AER-19 is done.',
  refusal: null,
  stamp: 's',
  ...over,
});

const view = (over: Partial<SplitView> = {}): SplitView => ({
  open: true,
  opened: 'AER-20',
  leaf: false,
  choice: false,
  marked: false,
  epic: 'AER-12',
  opening: false,
  plan: plan(),
  reading: false,
  ticks: { blocked: new Set(['AER-20']), off: new Set() },
  followed: new Map(),
  why: new Map([['AER-20', 'Waiting on a person.']]),
  words: 'Has the provider approved our account?',
  title: null,
  day: '',
  notWaiting: new Set(),
  notice: null,
  error: null,
  busy: false,
  off: null,
  ...over,
});

const split = (over: Partial<SplitView> = {}): Split => ({
  state: view(over),
  view: () => view(over),
  ask: vi.fn(),
  toggle: vi.fn(),
  setWords: vi.fn(),
  setTitle: vi.fn(),
  setDay: vi.fn(),
  toggleNotWaiting: vi.fn(),
  confirm: vi.fn(),
  askSession: vi.fn(),
  close: vi.fn(),
  handle: vi.fn(),
});

const html = (s: Split, canAsk = true) =>
  renderToStaticMarkup(<SplitDialog split={s} deferred={new Set(['Dreams'])} canAsk={canAsk} />).replace(/<!-- -->/g, '');
const text = (s: Split) => html(s).replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ');

describe('SplitDialog', () => {
  it('draws nothing while it is not open', () => {
    expect(html(split({ open: false }))).not.toContain('Split AER');
  });

  it('is about the epic, wherever it was opened, and fills the question', () => {
    const out = html(split());

    expect(out).toContain('Split AER-12 at its blocker');
    expect(out).toContain('What is it waiting for?');
    expect(out).toContain('Has the provider approved our account?');
  });

  it('lists what moves with why and what it waits on, and what stays with its column', () => {
    const out = text(split());

    expect(out).toContain('Moves to a new epic, parked');
    expect(out).toContain('AER-20 AER-20 title Waiting on a person.');
    expect(out).toContain('waits on AER-20');
    expect(out).toContain('Stays, and finishes');
    expect(out).toContain('8 done');
    expect(out).toContain('AER-19 AER-19 title In Progress');
  });

  it('ticks what moves, leaves a stayer unticked, and gives a ticket in a deferred column no tick', () => {
    const out = html(split());

    expect(out.match(/type="checkbox"/g)).toHaveLength(4); // AER-20, AER-21, AER-19 and the one that waits on the epic
    expect(out).toMatch(/checked=""[^>]*\/><span class="hatch-split-ticket"><span><code>AER-20/);
    expect(out).not.toMatch(/checked=""[^>]*\/><span class="hatch-split-ticket"><span><code>AER-19/);
    expect(out).toContain('AER-18');
  });

  it('shows a story cut in two as a heading on each side', () => {
    const cut = plan({
      moves: [ticket('AER-22', { parentKey: 'AER-21' })],
      stays: [ticket('AER-23', { parentKey: 'AER-21' })],
      cuts: [{ key: 'AER-21', title: 'Cut story', goes: ['AER-22'], stays: ['AER-23'] }],
    });
    const out = text(split({ plan: cut }));

    expect(out.match(/AER-21 Cut story/g)).toHaveLength(2);
    expect(out).toContain('part of it moves');
    expect(out).toContain('part of it stays');
  });

  it('says when it can close, who waits elsewhere, and who waits for both halves', () => {
    const out = html(split()).replace(/<[^>]+>/g, '');

    expect(out).toContain('AER-12 can close once AER-19 is done.');
    expect(out).toContain('AER-31, elsewhere, waits on AER-20. It will wait until this is back.');
    expect(out).toContain('AER-50 Waits on the epic, waits for both halves');
  });

  it('holds the suggested title, in the field called New epic', () => {
    const out = html(split());

    expect(out).toContain('New epic');
    expect(out).toContain('value="Saved cards, part 2"');
    expect(html(split({ title: 'My own' }))).toContain('value="My own"');
  });

  it('has a date field called Look again on, empty to begin with and no earlier than today', () => {
    const out = html(split());

    expect(text(split())).toContain('Look again on');
    expect(out).toMatch(/<input[^>]*type="date"[^>]*>/);
    expect(out).toMatch(/<input[^>]*type="date"[^>]*value=""/);
    expect(out).toContain(`min="${todayUtc()}"`);
    expect(html(split({ day: '2027-01-03' }))).toContain('value="2027-01-03"');
  });

  it('shows the same field where the epic is parked whole', () => {
    const whole = split({ plan: plan({ whole: true, title: null, moves: [], stays: [], done: 0, closes: null }), off: null });

    expect(text(whole)).toContain('Look again on');
    expect(html(whole)).toMatch(/<input[^>]*type="date"/);
  });

  it('shows no field while it is closed or has no epic to split', () => {
    expect(text(split({ open: false }))).not.toContain('Look again on');
    expect(text(split({ opening: true, plan: null, epic: null }))).not.toContain('Look again on');
  });

  it('says why the press is off for a day before today, and for a whole epic with a day and no question', () => {
    expect(text(split({ day: '2020-01-01', off: 'day' }))).toContain('Pick today or a later day.');
    expect(text(split({ day: '2027-01-03', off: 'dayNeedsQuestion' }))).toContain(
      'A day to look again needs what it is waiting for.',
    );
  });

  it('disables the field while the press is on its way', () => {
    expect(html(split({ busy: true }))).toMatch(/<input[^>]*type="date"[^>]*disabled/);
  });

  it('counts what it may not name', () => {
    expect(text(split({ plan: plan({ hidden: 2 }) }))).toContain('2 more tickets are under it, or wait on it, that you cannot see.');
  });

  it('keeps the press off with the server’s own sentence above the lists', () => {
    const refused = split({ plan: plan({ refusal: 'AER-21 waits on AER-20, so it moves with it.' }), off: 'refused' });
    const out = html(refused);

    expect(out).toContain('AER-21 waits on AER-20, so it moves with it.');
    expect(out).toMatch(/<button[^>]*disabled[^>]*>[^<]*(<[^>]+>)*Split and park/);
  });

  it('says to tick a ticket where nothing moves', () => {
    expect(text(split({ off: 'tick' }))).toContain('Tick a ticket to move.');
  });

  it('shows the stale-plan sentence, and keeps the lists drawn busy rather than blank', () => {
    const out = html(split({ notice: 'AER-12 changed since the plan was read. Read it again.', reading: true }));

    expect(out).toContain('AER-12 changed since the plan was read. Read it again.');
    expect(out).toContain('aria-busy="true"');
    expect(out).toContain('AER-20 title');
  });

  it('says so in place of the lists where nothing is done and nothing would stay, and presses Park it whole', () => {
    const whole = split({ plan: plan({ whole: true, title: null, moves: [], stays: [], done: 0, closes: null }), off: null });
    const out = text(whole);

    expect(out).toContain('Park it whole');
    expect(out).not.toContain('Split and park');
    expect(out).toContain('there is nothing to split off');
    expect(out).not.toContain('Moves to a new epic, parked');
    expect(out).not.toContain('New epic');
    expect(out).toContain('(optional)');
  });

  it('draws no lists while it opens', () => {
    const out = text(split({ opening: true, plan: null, epic: null }));

    expect(out).toContain('Split at its blocker');
    expect(out).not.toContain('Split AER-20');
    expect(out).toContain('Reading what would move');
    expect(out).not.toContain('Moves to a new epic');
  });

  it('puts the presses in the footer, and leaves the cross and the button to send nothing', () => {
    const out = html(split());

    expect(out).toContain('hatch-modal__foot');
    expect(out).toContain('Leave it as it is');
  });
});

describe('SplitDialog, a ticket with nothing under it', () => {
  const alone = (over: Partial<SplitView> = {}) =>
    split({
      opened: 'AER-40',
      epic: 'AER-40',
      leaf: true,
      choice: true,
      plan: plan({ key: 'AER-40', whole: true, moves: [], stays: [], elsewhere: [], waitOnEpic: [], closes: 'Nothing would stay to close.' }),
      words: 'Which terms?',
      ...over,
    });
  const press = (markup: string, name: string) => markup.match(new RegExp(`<button[^>]*>(?:<[^>]*>)*${name}<`))?.[0];

  it('offers Park it whole and then a session, and only Leave it in the footer', () => {
    const markup = html(alone());

    expect(markup).toContain('Split AER-40 at its blocker');
    expect(markup).toContain('>What is it waiting for?<');
    expect(markup).toContain('Is all of it blocked, or only a part?');
    expect(markup.indexOf('Park it whole')).toBeLessThan(markup.indexOf('Have a session split it'));
    expect(markup).toContain('Nothing in it goes on until you lift the pause.');
    expect(markup).toContain('What can be built goes on.');
    expect(markup.split('Park it whole')).toHaveLength(2);
    expect(markup).not.toContain('Split and park');
  });

  it('offers no tick for who waits on both halves, since nothing is cut here', () => {
    const waits = plan({ key: 'AER-40', whole: true, moves: [], waitOnEpic: [{ key: 'AER-50', title: 'Waits', waitsOn: 'AER-40' }] });

    expect(html(alone({ plan: waits }))).not.toContain('waits for both halves');
  });

  it('turns the session press off while the field is empty', () => {
    expect(press(html(alone({ words: ' ' })), 'Have a session split it')).toContain('disabled');
    expect(press(html(alone()), 'Have a session split it')).not.toContain('disabled');
  });

  it('draws no session press for a reader who may not ask, or on a marked ticket', () => {
    expect(html(alone(), false)).not.toContain('Have a session split it');
    expect(html(alone({ marked: true }))).not.toContain('Have a session split it');
    expect(html(alone(), false)).toContain('Park it whole');
  });

  it('under another ticket, asks about a part below the lists and keeps the footer press', () => {
    const markup = html(split({ leaf: true }));

    expect(markup).toContain('Only part of <code>AER-20</code> is blocked?');
    expect(markup.indexOf('Only part of')).toBeGreaterThan(markup.indexOf('Stays, and finishes'));
    expect(markup).toContain('Have a session split it');
    expect(markup).toContain('Split and park');
  });

  it('asks nothing of the kind where the ticket has something under it', () => {
    expect(html(split())).not.toContain('Have a session split it');
  });
});
