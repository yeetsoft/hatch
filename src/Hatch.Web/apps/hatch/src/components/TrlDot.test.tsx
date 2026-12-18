import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { CapabilityDot } from './CapabilityDot';
import { TrlDot } from './TrlDot';

/* Which class each look takes, and its name. The rings are held by
   lib/trlCss.test.ts and seen in the driver. */
const LOOKS = [
  ['delivered', 'holds', 'Holds'],
  ['stopped', 'stopped', 'Stopped holding'],
  ['waiting', 'waiting', 'Waiting on a person'],
  ['in-progress', 'in-flight', 'In flight'],
  ['not-started', 'not-started', 'Not started'],
] as const;

describe.each(LOOKS)('a %s dot', (look, cls, words) => {
  it('takes its own class and says which it is', () => {
    expect(renderToStaticMarkup(<TrlDot look={look} />)).toBe(
      `<span class="hatch-trl-dot hatch-trl-dot--${cls}" role="img" aria-label="${words}"></span>`,
    );
  });

  it('gives the numbered dot the same class', () => {
    expect(renderToStaticMarkup(<CapabilityDot state={look} number={6} />)).toBe(
      `<span class="hatch-capability-dot hatch-capability-dot--${cls}">6</span>`,
    );
  });
});
