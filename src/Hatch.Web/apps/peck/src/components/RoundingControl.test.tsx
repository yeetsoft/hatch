import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { RoundingStep } from '../keep/timeMonth';
import type { WorkOutcome } from '../keep/workSession';
import { findAll, flush } from './testHelpers';

/* One slot of state, so the component can be called and read without a DOM, as ClockedInBar.test.tsx does. */
let slot: unknown = undefined;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (initial: unknown) => [slot === undefined ? initial : slot, (next: unknown) => (slot = next)],
}));

let online = true;
vi.mock('../lib/useSignal', () => ({ useSignal: () => online }));

const setRounding = vi.fn<(step: RoundingStep) => Promise<WorkOutcome>>();
vi.mock('../keep', () => ({ keep: { setRounding: (step: RoundingStep) => setRounding(step) } }));

const { RoundingControl } = await import('./TimeScreen');

const draw = (step: RoundingStep, onChanged: () => void) => renderToStaticMarkup(<RoundingControl step={step} onChanged={onChanged} />);
const radio = (step: RoundingStep, onChanged: () => void, value: RoundingStep) => findAll(RoundingControl({ step, onChanged }), 'input').find((input) => input.props.value === value)!;

beforeEach(() => {
  slot = undefined;
  online = true;
  setRounding.mockReset().mockResolvedValue({ kind: 'ok' });
});

describe('<RoundingControl>', () => {
  it('has a legend and the three choices, the step in force checked', () => {
    const html = draw('quarter', () => {});

    expect(html).toContain('Round hours');
    expect(html).toMatch(/Exact[\s\S]*Quarter hour[\s\S]*Half hour/);
    expect(html).toMatch(/checked="" value="quarter"/);
    expect(html).not.toMatch(/checked="" value="none"/);
  });

  it('is disabled, with a sentence of its own, where there is no signal', () => {
    online = false;

    const html = draw('none', () => {});

    expect(html).toMatch(/<fieldset[^>]*disabled=""/);
    expect(html).toContain('Round hours needs signal.');
  });

  it('does nothing when the choice already in force is pressed again', () => {
    radio('quarter', () => {}, 'quarter').props.onChange();

    expect(setRounding).not.toHaveBeenCalled();
  });

  it('shows the choice at once, sends the put, and rereads the month once it lands', async () => {
    const onChanged = vi.fn();

    radio('none', onChanged, 'quarter').props.onChange();
    expect(setRounding).toHaveBeenCalledWith('quarter');
    expect(draw('none', onChanged)).toMatch(/checked="" value="quarter"/);
    await flush();

    expect(onChanged).toHaveBeenCalledTimes(1);
    expect(draw('none', onChanged)).toMatch(/checked="" value="quarter"/);
  });

  it('reverts to the step given, and shows Hatch’s sentence, where the put is refused', async () => {
    setRounding.mockResolvedValue({ kind: 'refused', sentence: 'the rounding needs a step' });
    const onChanged = vi.fn();

    radio('none', onChanged, 'half').props.onChange();
    await flush();

    expect(onChanged).not.toHaveBeenCalled();
    const html = draw('none', onChanged);
    expect(html).toMatch(/checked="" value="none"/);
    expect(html).toContain('the rounding needs a step');
  });

  it('says needs signal where the put itself answers so', async () => {
    setRounding.mockResolvedValue({ kind: 'needs-signal' });
    const onChanged = vi.fn();

    radio('none', onChanged, 'quarter').props.onChange();
    await flush();

    expect(draw('none', onChanged)).toContain('Round hours needs signal.');
  });
});
