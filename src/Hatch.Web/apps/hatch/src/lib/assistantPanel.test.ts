import { describe, expect, it } from 'vitest';
import { seedDraft } from './assistantPanel';

describe('seedDraft', () => {
  it('keeps what is in memory over an empty store', () => {
    expect(seedDraft('Why?', '')).toBe('Why?');
  });

  it('takes the stored text into an empty box', () => {
    expect(seedDraft('', 'half a thought')).toBe('half a thought');
  });

  it('is empty where both are', () => {
    expect(seedDraft('', '')).toBe('');
  });

  it('prefers what is in memory where both hold text', () => {
    expect(seedDraft('newer', 'older')).toBe('newer');
  });
});
