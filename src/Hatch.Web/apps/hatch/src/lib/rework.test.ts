import { describe, expect, it } from 'vitest';
import { cellWords, changeWords, compare, dollars, NO_TRUNK_PRS, oneDecimal, whole } from './rework';

describe('compare', () => {
  it('reads a rise in rework as worse', () => {
    expect(compare(10, 8, 'rework')).toEqual({ diff: 2, percent: 25, tone: 'worse' });
  });

  it('reads a fall in rework as better', () => {
    expect(compare(1, 2, 'rework')).toEqual({ diff: -1, percent: -50, tone: 'better' });
  });

  it('reads an equal figure as the same', () => {
    expect(compare(3, 3, 'rework')).toEqual({ diff: 0, percent: 0, tone: 'same' });
  });

  it('never colours a volume, whichever way it moves', () => {
    expect(compare(10, 8, 'volume').tone).toBe('same');
    expect(compare(1, 2, 'volume').tone).toBe('same');
    expect(compare(3, 3, 'volume').tone).toBe('same');
  });

  it('has no percentage where the window before was 0, but still a diff and a tone', () => {
    expect(compare(4, 0, 'rework')).toEqual({ diff: 4, percent: null, tone: 'worse' });
  });

  it('compares 0 with 0 as no change', () => {
    expect(compare(0, 0, 'rework')).toEqual({ diff: 0, percent: null, tone: 'same' });
  });

  it('compares nothing with a missing figure on either side', () => {
    const none = { diff: null, percent: null, tone: null };

    expect(compare(null, 2, 'rework')).toEqual(none);
    expect(compare(2, null, 'rework')).toEqual(none);
    expect(compare(null, null, 'volume')).toEqual(none);
  });

  it('throws away float noise rather than reading it as a rise', () => {
    // 0.1 + 0.2 is 0.30000000000000004, which is not more than 0.3.
    expect(compare(0.1 + 0.2, 0.3, 'rework')).toEqual({ diff: 0, percent: 0, tone: 'same' });
  });

  it('rounds the percentage to a whole number', () => {
    expect(compare(10, 3, 'rework').percent).toBe(233);
  });
});

describe('changeWords', () => {
  it('writes a rise with a glyph, a sign and a percentage', () => {
    expect(changeWords(compare(10, 8, 'rework'), whole)).toBe('▲ +2 (+25%)');
  });

  it('writes a fall with a glyph and a sign', () => {
    expect(changeWords(compare(1, 2, 'rework'), whole)).toBe('▼ -1 (-50%)');
  });

  it('leaves the percentage off where the window before was 0', () => {
    expect(changeWords(compare(1, 0, 'volume'), whole)).toBe('▲ +1');
  });

  it('keeps the glyph on a volume, which is uncoloured but still moved', () => {
    expect(changeWords(compare(8, 10, 'volume'), whole)).toBe('▼ -2 (-20%)');
  });

  it('says no change for an equal figure', () => {
    expect(changeWords(compare(3, 3, 'rework'), whole)).toBe('no change');
  });

  it('reads a dash where either side is missing', () => {
    expect(changeWords(compare(null, 3, 'rework'), whole)).toBe('-');
    expect(changeWords(compare(3, null, 'rework'), whole)).toBe('-');
  });

  it('writes a rate to one decimal and dollars as the rest of the app does', () => {
    expect(changeWords(compare(2.5, 2.25, 'rework'), oneDecimal)).toBe('▲ +0.3 (+11%)');
    expect(changeWords(compare(1.5, 0.5, 'rework'), dollars)).toBe('▲ +$1.00 (+200%)');
    expect(changeWords(compare(0.0012, 0.0042, 'rework'), dollars)).toBe('▼ -$0.0030 (-71%)');
  });
});

describe('cellWords', () => {
  it('reads a missing figure as none, never 0', () => {
    expect(cellWords(null, whole)).toBe('none');
    expect(cellWords(null, dollars)).toBe('none');
  });

  it('keeps a real 0 as 0', () => {
    expect(cellWords(0, whole)).toBe('0');
    expect(cellWords(0, oneDecimal)).toBe('0.0');
  });

  it('formats a rate to one decimal and a cost as money', () => {
    expect(cellWords(1.25, oneDecimal)).toBe('1.3');
    expect(cellWords(3.4, dollars)).toBe('$3.40');
  });
});

describe('NO_TRUNK_PRS', () => {
  it('says the project lands on the trunk', () => {
    expect(NO_TRUNK_PRS).toBe('none - lands on the trunk');
  });
});
