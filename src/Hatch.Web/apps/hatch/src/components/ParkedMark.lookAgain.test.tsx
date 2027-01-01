import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { isValidElement, type ReactNode } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { Parked } from '../types';

/* There is no DOM here, so a press cannot be fired. The one hook the line uses is given slots that outlive
   a call, and the element tree it answers is walked for the date and the two buttons. */
const rt = vi.hoisted(() => ({ slots: [] as unknown[], at: 0 }));
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (initial: unknown) => {
    const index = rt.at++;
    if (!(index in rt.slots)) rt.slots[index] = initial;
    return [
      rt.slots[index],
      (next: unknown) => {
        rt.slots[index] = typeof next === 'function' ? next(rt.slots[index]) : next;
      },
    ];
  },
}));

import { ParkedLine, ParkedMark } from './ParkedMark';
import { todayUtc } from '../lib/parkedWords';

const Q = 'Has the payments provider approved our account?';
const since = new Date(Date.now() - 12 * 86_400_000).toISOString();
const card = (over: Partial<Parked> = {}) => ({
  projectKey: 'AER',
  parked: { pause: 'own', from: null, since, by: null, waitsFor: { issueKey: 'AER-40', body: Q }, ...over } as Parked,
});

type Props = Parameters<typeof ParkedLine>[0];
const draw = (props: Props) => {
  rt.at = 0;
  return ParkedLine(props);
};

function walk(node: ReactNode, visit: (element: { type: unknown; props: Record<string, unknown> }) => void): void {
  if (Array.isArray(node)) return node.forEach((child) => walk(child, visit));
  if (!isValidElement(node)) return;
  const element = node as unknown as { type: unknown; props: Record<string, unknown> };
  visit(element);
  walk(element.props.children as ReactNode, visit);
}
const parts = (node: ReactNode) => {
  const found: { date?: Record<string, unknown>; buttons: Record<string, Record<string, unknown>> } = { buttons: {} };
  walk(node, ({ type, props }) => {
    if (type === 'input' && props.type === 'date') found.date = props;
    if (typeof type !== 'string' && (props.children === 'Set' || props.children === 'Clear')) {
      found.buttons[props.children as string] = props;
    }
  });
  return found;
};
const html = (props: Props) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ParkedLine {...props} />
    </MemoryRouter>,
  );

describe('the look-again control on the parked line', () => {
  beforeEach(() => {
    rt.slots = [];
    rt.at = 0;
  });

  it('draws a date, empty to begin with, and a Set that waits for a day; no Clear until one is saved', () => {
    const found = parts(draw({ card: card(), onLookAgain: vi.fn() }));

    expect(found.date).toMatchObject({ type: 'date', value: '', min: todayUtc() });
    expect(found.buttons.Set.disabled).toBe(true);
    expect(found.buttons.Clear).toBeUndefined();
    expect(html({ card: card(), onLookAgain: vi.fn() })).toContain('Look again on</span>');
  });

  it('saves on the press of Set and never on change', () => {
    const onLookAgain = vi.fn();
    const props = { card: card(), onLookAgain };
    const typed = parts(draw(props)).date?.onChange as (e: unknown) => void;
    typed({ target: { value: '0002-01-01' } });

    expect(onLookAgain).not.toHaveBeenCalled();
    const found = parts(draw(props));
    expect(found.date?.value).toBe('0002-01-01');
    expect(found.buttons.Set.disabled).toBe(false);
    (found.buttons.Set.onClick as () => void)();
    expect(onLookAgain).toHaveBeenCalledExactlyOnceWith('0002-01-01');
  });

  it('holds a saved day, leaves Set off while the draft is that day, and Clear sends null', () => {
    const onLookAgain = vi.fn();
    const props = { card: card({ lookAgainOn: '2027-03-03' }), onLookAgain };
    const found = parts(draw(props));

    expect(found.date?.value).toBe('2027-03-03');
    expect(found.buttons.Set.disabled).toBe(true);
    (found.buttons.Clear.onClick as () => void)();
    expect(onLookAgain).toHaveBeenCalledExactlyOnceWith(null);
    expect(parts(draw(props)).date?.value).toBe('');
  });

  it('follows a saved day that moves under it', () => {
    parts(draw({ card: card({ lookAgainOn: '2027-03-03' }), onLookAgain: vi.fn() }));

    // React draws again at once when the line sets state while rendering; here that second draw is asked for.
    const moved = { card: card({ lookAgainOn: '2027-04-01' }), onLookAgain: vi.fn() };
    draw(moved);
    expect(parts(draw(moved)).date?.value).toBe('2027-04-01');
  });

  it('disables both buttons while a save is out', () => {
    const found = parts(draw({ card: card({ lookAgainOn: '2027-03-03' }), onLookAgain: vi.fn(), busy: true }));

    expect(found.buttons.Set.disabled).toBe(true);
    expect(found.buttons.Clear.disabled).toBe(true);
  });

  it('draws no control without onLookAgain, for a ticket parked by an epic, or one that waits for nothing', () => {
    const none = (props: Props) => parts(draw(props));

    expect(none({ card: card() }).date).toBeUndefined();
    expect(none({ card: card({ pause: 'ancestor', from: 'AER-9', lookAgainOn: '2027-03-03' }), onLookAgain: vi.fn() }).date).toBeUndefined();
    expect(none({ card: card({ waitsFor: null }), onLookAgain: vi.fn() }).date).toBeUndefined();
  });
});

describe('the look-again day, said', () => {
  it('says the day after the question, which keeps its own question mark', () => {
    const said = html({ card: card({ lookAgainOn: '2027-03-03' }) });

    expect(said).toContain('Look again on 3 March.');
    expect(said).not.toContain('?.');
    expect(said).not.toContain('??');
  });

  it('adds a full stop after a question that ends without one', () => {
    const said = html({ card: card({ lookAgainOn: '2027-03-03', waitsFor: { issueKey: 'AER-40', body: 'Is the account approved' } }) });

    expect(said).toContain('Is the account approved</a></span>. Look again on 3 March.');
  });

  it('says the epic\'s day on a ticket under it, with no control', () => {
    const under = card({ pause: 'ancestor', from: 'AER-9', waitsFor: undefined, lookAgainOn: '2027-03-03' });
    const said = html({ card: under, onLookAgain: vi.fn() });

    expect(said).toContain('Look again on 3 March.');
    expect(said).not.toContain('type="date"');
  });

  it('says nothing of a day where none is set', () => {
    expect(html({ card: card() })).not.toContain('Look again');
  });

  it('puts a small mark beside the pause glyph and the day in the hover sentence', () => {
    const marked = renderToStaticMarkup(<ParkedMark card={card({ lookAgainOn: '2027-03-03' })} />);

    expect(marked).toContain('class="hatch-card-look-again"');
    expect(marked).toMatch(/⏸<\/span><span aria-hidden="true" class="hatch-card-look-again">🗓<\/span> 12d/);
    expect(marked).toContain(`Waiting for: ${Q} Look again on 3 March&quot;`.replace('&quot;', '"'));
  });

  it('has no mark where there is no day', () => {
    expect(renderToStaticMarkup(<ParkedMark card={card()} />)).not.toContain('hatch-card-look-again');
  });
});
