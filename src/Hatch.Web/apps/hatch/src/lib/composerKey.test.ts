import { describe, expect, it } from 'vitest';
import { sendsMessage } from './composerKey';

const press = (key: string, over: { shiftKey?: boolean; isComposing?: boolean; keyCode?: number } = {}) => ({
  key,
  shiftKey: false,
  isComposing: false,
  ...over,
});

describe('sendsMessage', () => {
  it('sends on Enter', () => {
    expect(sendsMessage(press('Enter'))).toBe(true);
    expect(sendsMessage(press('a'))).toBe(false);
  });

  it('breaks the line on Shift+Enter', () => {
    expect(sendsMessage(press('Enter', { shiftKey: true }))).toBe(false);
  });

  it('waits out an input method composing', () => {
    expect(sendsMessage(press('Enter', { isComposing: true }))).toBe(false);
    expect(sendsMessage(press('Enter', { keyCode: 229 }))).toBe(false);
  });
});
