import { isValidElement, type ReactElement, type ReactNode } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';

let on: boolean | undefined = true;
/* One slot of state, so the component can be called and read without a DOM, as useClockOn.test.ts does. */
let slot: unknown = null;
vi.mock('react', async (original) => ({ ...(await original<typeof import('react')>()), useState: () => [slot, (next: unknown) => (slot = next)] }));
const setClock = vi.fn<(on: boolean) => Promise<void>>();
vi.mock('../lib/useClockOn', () => ({ useClockOn: () => on }));
vi.mock('../keep', () => ({ keep: { setClock: (value: boolean) => setClock(value) } }));

const { ClockSwitch } = await import('./ClockSwitch');

beforeEach(() => {
  on = true;
  slot = null;
  setClock.mockReset();
  setClock.mockResolvedValue(undefined);
});

/** The first element in `node` of this type, so the handler can be reached without a DOM. */
function find(node: ReactNode, type: string): ReactElement<Record<string, unknown>> | undefined {
  if (!isValidElement(node)) return undefined;
  const element = node as ReactElement<Record<string, unknown>>;
  if (element.type === type) return element;
  const children = element.props.children as ReactNode;
  for (const child of Array.isArray(children) ? children : [children]) {
    const found = find(child, type);
    if (found) return found;
  }
  return undefined;
}

describe('<ClockSwitch>', () => {
  it('is a labelled switch, with a line saying what off does', () => {
    const markup = renderToStaticMarkup(<ClockSwitch />);

    expect(markup).toMatch(/<input[^>]*type="checkbox"[^>]*role="switch"/);
    expect(markup).toContain('Keep time on my todos');
    expect(markup).toContain('Off: focus keeps no time on any device. Time already kept stays.');
  });

  it('is checked where the clock is on, and not where it is off', () => {
    on = true;
    expect(renderToStaticMarkup(<ClockSwitch />)).toContain('checked=""');
    on = false;
    expect(renderToStaticMarkup(<ClockSwitch />)).not.toContain('checked=""');
  });

  it('is disabled until the setting is read', () => {
    on = undefined;
    const markup = renderToStaticMarkup(<ClockSwitch />);
    expect(markup).toContain('disabled=""');
    expect(markup).not.toContain('checked=""');

    on = false;
    expect(renderToStaticMarkup(<ClockSwitch />)).not.toContain('disabled=""');
  });

  it('turns the clock off, or on, through keep', () => {
    const input = find(ClockSwitch(), 'input')!;
    const change = input.props.onChange as (event: { target: { checked: boolean } }) => void;

    change({ target: { checked: false } });
    change({ target: { checked: true } });

    expect(setClock.mock.calls).toEqual([[false], [true]]);
  });

  it('shows what was chosen at once, until the stored value moves', () => {
    on = true;
    const change = find(ClockSwitch(), 'input')!.props.onChange as (event: { target: { checked: boolean } }) => void;
    change({ target: { checked: false } });
    expect(slot).toEqual({ was: true, on: false });
    expect(renderToStaticMarkup(<ClockSwitch />)).not.toContain('checked=""');

    // Saved: the stored value now reads off, and it is the stored value that shows.
    on = false;
    expect(renderToStaticMarkup(<ClockSwitch />)).not.toContain('checked=""');
  });

  it('puts the switch back where the save is refused', async () => {
    setClock.mockRejectedValue(new Error('storage'));
    const change = find(ClockSwitch(), 'input')!.props.onChange as (event: { target: { checked: boolean } }) => void;
    change({ target: { checked: false } });
    await Promise.resolve();
    await Promise.resolve();
    expect(slot).toBeNull();
  });

  it('swallows a refusal, so a phone that cannot save says nothing worse than the switch not moving', async () => {
    setClock.mockRejectedValue(new Error('storage'));
    const input = find(ClockSwitch(), 'input')!;
    const change = input.props.onChange as (event: { target: { checked: boolean } }) => void;

    expect(() => change({ target: { checked: false } })).not.toThrow();
    await Promise.resolve();
  });
});
