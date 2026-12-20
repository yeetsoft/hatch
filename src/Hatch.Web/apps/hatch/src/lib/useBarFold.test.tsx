import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { barShape } from './barFold';
import { BarFoldContext, useBarFold } from './useBarFold';
import type { BarFoldValue } from './useBarFold';

function Reader() {
  const { batteryFolded, robotFolded, usageOpen, attentionOpen } = useBarFold();
  return <p>{`${batteryFolded}|${robotFolded}|${usageOpen}|${attentionOpen}`}</p>;
}

const value: BarFoldValue = {
  ...barShape(8),
  step: 8,
  setStep: () => {},
  usageOpen: false,
  setUsageOpen: () => {},
  attentionOpen: true,
  setAttentionOpen: () => {},
};

describe('useBarFold', () => {
  it('reads what the provider holds', () => {
    const html = renderToStaticMarkup(
      <BarFoldContext.Provider value={value}>
        <Reader />
      </BarFoldContext.Provider>,
    );
    expect(html).toBe('<p>true|false|false|true</p>');
  });

  it('throws outside the provider, as the attention context does', () => {
    expect(() => renderToStaticMarkup(<Reader />)).toThrow('useBarFold outside BarFoldProvider');
  });
});
