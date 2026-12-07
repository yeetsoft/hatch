import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { ShownTodo } from '../keep';
import { formatDate } from '../lib/formatDate';
import { formatTime } from '../lib/formatTime';
import { todoActions } from '../lib/useTodoActions';

// `renderMarkdown` wraps DOMPurify, which needs a real `window`: stood in for, as the todo page's test does.
vi.mock('../lib/renderMarkdown', () => ({
  renderMarkdown: (source: string) => source.replace(/<script[^>]*>.*?<\/script>/gi, ''),
}));

const { FocusBody, Ways, handOffFrom } = await import('./FocusScreen');

const now = new Date('2026-12-05T12:00:00Z');

const todo = (overrides: Partial<ShownTodo> = {}): ShownTodo => ({
  key: 'TODO-3',
  title: 'Draft the scope note',
  state: 'open',
  inInbox: false,
  askedBy: null,
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-02T09:00:00Z',
  closedAt: null,
  tickets: [],
  comments: [],
  events: [],
  ...overrides,
});

const comment = (id: number, createdAt: string, body: string, kind = 'comment') => ({ id, author: 'Mary', body, kind, createdAt });

const actionsOf = (overrides: Partial<ShownTodo> = {}) =>
  todoActions({ todo: todo(overrides), copied: false, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {} });

const body = (overrides: Partial<ShownTodo> = {}, extra: Partial<Parameters<typeof FocusBody>[0]> = {}) =>
  renderToStaticMarkup(
    <FocusBody
      todo={todo(overrides)}
      now={now}
      actions={actionsOf(overrides)}
      note=""
      onNoteChange={() => {}}
      onLog={() => {}}
      onClose={() => {}}
      position={null}
      next="Call Omar"
      closedWhy={null}
      onDone={() => {}}
      onNotNow={() => {}}
      onNext={() => {}}
      {...extra}
    />,
  );

describe('<FocusBody>', () => {
  it('opens with a close button and the word Focus, before anything else', () => {
    const markup = body();

    expect(markup).toMatch(/<button[^>]*class="peck-focus-close"[^>]*aria-label="Close"/);
    expect(markup).toContain('<p class="peck-focus-word">Focus</p>');
    expect(markup.indexOf('peck-focus-close')).toBeLessThan(markup.indexOf('peck-focus-title'));
  });

  it('draws the title as the page’s one h1', () => {
    expect(body()).toContain('<h1 class="peck-focus-title">Draft the scope note</h1>');
  });

  it('says who asked, where it came from and the day', () => {
    const markup = body({ askedBy: { name: 'Dana', personId: null }, source: { kind: 'meeting', quote: null, link: null, name: null } });

    expect(markup).toContain('Dana');
    expect(markup).toContain(`asked, from a meeting, ${formatDate('2026-12-02T09:00:00Z')}`);
  });

  it('says only what there is: the source alone, the asker alone, or the day alone', () => {
    const day = formatDate('2026-12-02T09:00:00Z');

    expect(body({ source: { kind: 'email', quote: null, link: null, name: null } })).toContain(`From email, ${day}`);
    expect(body({ askedBy: { name: 'Dana', personId: null } })).toContain(`asked, ${day}`);
    expect(body()).toContain(`Added ${day}`);
  });

  it('draws the quote where there is one, and no quote where there is none', () => {
    expect(body({ source: { kind: 'slack', quote: 'One page I can forward', link: null, name: null } })).toContain('<blockquote class="peck-focus-quote">“One page I can forward”</blockquote>');
    expect(body({ source: { kind: 'slack', quote: null, link: null, name: null } })).not.toContain('blockquote');
    expect(body()).not.toContain('blockquote');
  });

  it('keeps the strip under the bar', () => {
    const markup = body();

    expect(markup.indexOf('peck-focus-bar')).toBeLessThan(markup.indexOf('peck-sr-only'));
  });
});

describe('<FocusBody> Progress', () => {
  it('lists the comments oldest first, with the time of each', () => {
    const markup = body({
      comments: [comment(2, '2026-12-05T10:52:00Z', 'second'), comment(1, '2026-12-05T10:40:00Z', 'first')],
    });

    expect(markup).toContain('>Progress</h2>');
    expect(markup.indexOf('first')).toBeLessThan(markup.indexOf('second'));
    expect(markup).toContain(formatTime(Date.parse('2026-12-05T10:40:00Z')));
    expect(markup).toContain(formatTime(Date.parse('2026-12-05T10:52:00Z')));
  });

  it('names the day of a comment that is not from today, and not that of one from today', () => {
    const markup = body({ comments: [comment(1, '2026-12-03T10:40:00Z', 'old'), comment(2, '2026-12-05T11:50:00Z', 'new')] });

    expect(markup.match(/peck-focus-note-day/g)?.length).toBe(formatDate('2026-12-05T11:50:00Z') === formatDate(now.toISOString()) ? 1 : 2);
    expect(markup).toContain(`<span class="peck-focus-note-day">${formatDate('2026-12-03T10:40:00Z')}</span>`);
  });

  it('does not filter comments by kind', () => {
    const markup = body({ comments: [comment(1, '2026-12-05T10:40:00Z', 'from hatch', 'agent'), comment(2, '2026-12-05T10:41:00Z', 'from a person')] });

    expect(markup).toContain('from hatch');
    expect(markup).toContain('from a person');
  });

  it('keeps the heading with no comments, and draws no list', () => {
    const markup = body();

    expect(markup).toContain('>Progress</h2>');
    expect(markup).not.toContain('<ul class="peck-focus-notes"');
  });
});

describe('<FocusBody> the clock', () => {
  it('draws no card where the clock is not known, or the todo is closed', () => {
    expect(body()).not.toContain('peck-focus-clock');
    expect(body({}, { clock: null })).not.toContain('peck-focus-clock');
  });

  it('draws this sitting large, and the time on the todo in all under it', () => {
    const markup = body({}, { clock: { sitting: 1122, total: 2460 } });

    expect(markup).toMatch(/<p class="peck-focus-clock-time peck-count" aria-live="off">18:42<\/p>/);
    expect(markup).toContain('this sitting · 41 min on it in all');
  });

  it('turns to hours from the first hour', () => {
    expect(body({}, { clock: { sitting: 3600 + 125, total: 7500 } })).toContain('>1:02:05<');
    expect(body({}, { clock: { sitting: 3599, total: 3599 } })).toContain('>59:59<');
  });

  it('says under a minute for a todo with next to no time on it', () => {
    expect(body({}, { clock: { sitting: 5, total: 5 } })).toContain('under a minute on it in all');
  });

  it('puts the card between the title block and Progress, labelled for a screen reader, and does not announce the seconds', () => {
    const markup = body({ source: { kind: 'meeting', quote: 'One page', link: null, name: null } }, { clock: { sitting: 5, total: 5 } });

    expect(markup).toContain('aria-label="Time on this todo"');
    expect(markup.indexOf('peck-focus-quote')).toBeLessThan(markup.indexOf('peck-focus-clock'));
    expect(markup.indexOf('peck-focus-clock')).toBeLessThan(markup.indexOf('peck-focus-progress'));
    expect(markup).not.toMatch(/aria-live="(polite|assertive)"[^>]*>\d+:\d\d/);
  });

  it('offers Pause while it runs, and Resume while it is paused', () => {
    const running = body({}, { clock: { sitting: 5, total: 5 }, paused: false });
    const paused = body({}, { clock: { sitting: 5, total: 5 }, paused: true });

    expect(running).toMatch(/<button[^>]*aria-label="Pause"/);
    expect(running).not.toContain('Resume');
    expect(paused).toMatch(/<button[^>]*class="peck-focus-clock-button peck-focus-clock-resume"[^>]*>Resume<\/button>/);
    expect(paused).not.toContain('aria-label="Pause"');
  });
});

describe('<FocusBody> the note', () => {
  it('asks What moved? and has a Log button, off while the note is blank', () => {
    const blank = body();

    expect(blank).toContain('placeholder="What moved?"');
    expect(blank).toMatch(/<button type="submit" class="peck-focus-log-button" disabled="">Log<\/button>/);
    expect(body({}, { note: '   ' })).toMatch(/class="peck-focus-log-button" disabled=""/);
  });

  it('turns Log on once there is something to say', () => {
    expect(body({}, { note: 'Called Omar' })).not.toMatch(/class="peck-focus-log-button" disabled=""/);
  });
});

describe('<FocusBody> the way out', () => {
  it('shows every action of the one list as a button, in its order', () => {
    const markup = body();

    expect(markup).toContain('>Drop</button>');
    expect(markup).toContain('>Wait on it</button>');
    expect(markup).toContain('>Split</button>');
    expect(markup).toContain('>Copy link</button>');
    expect(markup.indexOf('>Drop<')).toBeLessThan(markup.indexOf('>Wait on it<'));
    expect(markup.indexOf('>Wait on it<')).toBeLessThan(markup.indexOf('>Split<'));
    expect(markup.indexOf('>Split<')).toBeLessThan(markup.indexOf('>Copy link<'));
    expect(markup).not.toContain('>Focus</button>');
  });

  it('shows Hand off in the row when the list has somebody else in it, and not otherwise', () => {
    const withOthers = body(
      {},
      { actions: todoActions({ todo: todo(), copied: false, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {}, canHandOff: true, handOff: () => {} }) },
    );

    expect(withOthers).toContain('>Hand off</button>');
    expect(withOthers.indexOf('>Copy link<')).toBeLessThan(withOthers.indexOf('>Hand off<'));
    expect(body()).not.toContain('Hand off');
  });

  it('does not show Hand off for a closed todo, though somebody could have it', () => {
    const actions = todoActions({ todo: todo({ state: 'done' }), copied: false, drop: () => {}, reopen: () => {}, waitOnIt: () => {}, split: () => {}, copy: () => {}, canHandOff: true, handOff: () => {} });

    expect(body({ state: 'done' }, { actions })).not.toContain('Hand off');
  });

  it('shows Reopen in Drop’s place for a closed todo, and says it is Dropped', () => {
    const markup = body({ state: 'dropped', closedAt: '2026-12-05T10:00:00Z', closedHere: true });

    expect(markup).toContain('>Reopen</button>');
    expect(markup).not.toContain('>Drop</button>');
    expect(markup).not.toContain('>Split</button>');
    expect(markup).toContain('Dropped');
  });

  it('turns Copy link off for a todo made here, with its reason beside it', () => {
    const markup = body({ madeHere: true, key: 'local-1' });

    expect(markup).toMatch(/<button[^>]*disabled=""[^>]*aria-describedby="peck-focus-why-copy-link"[^>]*>Copy link<\/button>/);
    expect(markup).toContain('Not sent yet, so it has no link');
  });

  it('draws no row at all where the list is empty', () => {
    expect(renderToStaticMarkup(<Ways actions={[]} />)).toBe('');
    expect(body({}, { actions: [] })).not.toContain('peck-focus-ways');
  });
});

describe('<FocusBody> which one this is', () => {
  it('says which one this is among today’s, on the right of the bar', () => {
    const markup = body({}, { position: { n: 2, of: 4 } });

    expect(markup).toContain('<p class="peck-focus-count peck-count">2 of 4 today</p>');
    expect(markup.indexOf('peck-focus-word')).toBeLessThan(markup.indexOf('peck-focus-count'));
    expect(markup.indexOf('peck-focus-count')).toBeLessThan(markup.indexOf('peck-focus-title'));
  });

  it('shows no count for a todo that is not above the line', () => {
    expect(body({}, { position: null })).not.toContain('peck-focus-count');
  });
});

describe('<FocusBody> the foot', () => {
  it('has Done, in the accent and wide, with Not now beside it, after the page', () => {
    const markup = body();

    expect(markup).toMatch(/<button type="button" class="peck-focus-done">Done<\/button><button type="button" class="peck-focus-notnow">Not now<\/button>/);
    expect(markup.indexOf('peck-focus-foot')).toBeGreaterThan(markup.indexOf('</main>'));
  });

  it('names the next todo, and says so on the last one', () => {
    expect(body({}, { next: 'Call Omar' })).toContain('<p class="peck-focus-next">Next: Call Omar</p>');
    expect(body({}, { next: null })).toContain('<p class="peck-focus-next">Last one.</p>');
  });

  it('gives Done and Not now way to one Next button for a todo that is closed, and says who closed it', () => {
    const markup = body({ state: 'done', closedAt: '2026-12-05T10:00:00Z' }, { closedWhy: 'Theo marked this done.' });

    expect(markup).toContain('Theo marked this done.');
    expect(markup).toMatch(/class="peck-focus-done">Next<\/button>/);
    expect(markup).not.toContain('>Done</button>');
    expect(markup).not.toContain('Not now');
  });

  it('offers the way back to the list where a closed todo has no next', () => {
    const markup = body({ state: 'dropped', closedAt: '2026-12-05T10:00:00Z', closedHere: true }, { next: null });

    expect(markup).toMatch(/class="peck-focus-done">Back to the list<\/button>/);
  });
});

describe('<FocusBody> the agent box', () => {
  const agent = { id: 'k1', name: 'Barn Helper' };

  it('draws the dashed box between the note and the ways out, where an agent is passed', () => {
    const markup = body({}, { agent, onAsk: () => {} });

    expect(markup).toContain('peck-focus-agent');
    expect(markup).toContain('Ask your agent');
    expect(markup).toContain('It drafts when you run it. You read it before anyone does.');
    expect(markup).toContain('>Draft it</button>');
    expect(markup.indexOf('peck-focus-log')).toBeLessThan(markup.indexOf('peck-focus-agent'));
    expect(markup.indexOf('peck-focus-agent')).toBeLessThan(markup.indexOf('peck-focus-ways'));
  });

  it('draws nothing where there is no agent to pass', () => {
    expect(body()).not.toContain('peck-focus-agent');
    expect(body({}, { agent: null, onAsk: () => {} })).not.toContain('peck-focus-agent');
  });

  it('says No signal in the box where there is none, and nothing where there is', () => {
    expect(body({}, { agent, noSignal: true, onAsk: () => {} })).toContain('No signal. Your agent is told when this phone has signal.');
    expect(body({}, { agent, onAsk: () => {} })).not.toContain('No signal');
  });
});

describe('handOffFrom', () => {
  const run = (next: ShownTodo | undefined) => {
    const order: string[] = [];
    const hold = vi.fn(() => void order.push('hold'));
    const endStretch = vi.fn(() => void order.push('endStretch'));
    const moveOn = vi.fn(() => void order.push('moveOn'));
    handOffFrom({ hold, endStretch, moveOn, next, done: 2 });
    return { order, hold, endStretch, moveOn };
  };

  it('holds the hand-off, ends the stretch, then moves on to the next todo', () => {
    const next = todo({ key: 'TODO-4' });
    const { order, hold, endStretch, moveOn } = run(next);

    expect(hold).toHaveBeenCalledTimes(1);
    expect(endStretch).toHaveBeenCalledTimes(1);
    expect(moveOn).toHaveBeenCalledExactlyOnceWith(next, 2);
    expect(order).toEqual(['hold', 'endStretch', 'moveOn']);
  });

  it('ends the stretch with no next todo, before focus leaves the handed-off one', () => {
    const { order, endStretch, moveOn } = run(undefined);

    expect(endStretch).toHaveBeenCalledTimes(1);
    expect(moveOn).toHaveBeenCalledExactlyOnceWith(undefined, 2);
    expect(order).toEqual(['hold', 'endStretch', 'moveOn']);
  });

  it('ends the stretch even when holding the hand-off does nothing', () => {
    const endStretch = vi.fn();
    const moveOn = vi.fn();
    handOffFrom({ hold: () => {}, endStretch, moveOn, next: undefined, done: 0 });

    expect(endStretch).toHaveBeenCalledTimes(1);
    expect(moveOn).toHaveBeenCalledTimes(1);
  });
});

describe('<FocusBody> an agent’s draft', () => {
  const draft = comment(4, '2026-12-05T09:00:00Z', 'Hi Dana, it ships today.', 'draft');
  const members = [{ personId: 'p1', name: 'Theo', role: 'owner', agent: 'Mary' }];

  it('is the same card in Progress, with Copy, under its time', () => {
    const markup = body({ comments: [draft] }, { members, ownerName: 'Theo' });

    expect(markup).toContain('<li class="peck-focus-note peck-focus-note--draft">');
    expect(markup).toContain('Draft from your agent · not sent');
    expect(markup).toContain('class="peck-draft-copy"');
    expect(markup.indexOf('peck-focus-note-when')).toBeLessThan(markup.indexOf('class="peck-draft"'));
    expect(markup).not.toContain('peck-focus-note-text');
  });

  it('names whose agent to another member', () => {
    expect(body({ comments: [draft] }, { members, ownerName: 'Dana' })).toContain('Draft from Theo’s agent · not sent');
  });
});
