import { describe, expect, it } from 'vitest';
import { insertText } from '@hatch/ui/markdownEditor';

describe('insertText', () => {
  it('replaces a selection and puts the caret after the text', () => {
    expect(insertText('hello world', 6, 11, 'X')).toEqual({ value: 'hello X', caret: 7 });
  });

  it('inserts at a bare caret', () => {
    expect(insertText('ab', 1, 1, '!![]')).toEqual({ value: 'a!![]b', caret: 5 });
  });
});
