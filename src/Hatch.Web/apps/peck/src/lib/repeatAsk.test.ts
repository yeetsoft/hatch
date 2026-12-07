import { describe, expect, it } from 'vitest';
import { askWords, findRepeat, isRepeat, repeatBody, REPEAT_KIND, timesAsked, wordsKey } from './repeatAsk';

const open = (title: string) => ({ state: 'open', title });

describe('askWords', () => {
  it('folds case, accents and punctuation, and drops small words and repeats', () => {
    expect(askWords('Price the Android-work, for Café café!')).toEqual(['price', 'android', 'work', 'cafe']);
  });

  it('is empty for a line of small words or marks', () => {
    expect(askWords('')).toEqual([]);
    expect(askWords('the of ...')).toEqual([]);
  });
});

describe('wordsKey', () => {
  it('is the same for lines that say the same words', () => {
    expect(wordsKey('Price the Android work')).toBe(wordsKey('price ANDROID work!'));
    expect(wordsKey('Price Android work')).toBe('price android work');
  });
});

describe('findRepeat', () => {
  it('matches a line that adds a small word', () => {
    const todo = open('Price Android work');
    expect(findRepeat('Price the Android work', [todo])).toBe(todo);
  });

  it('does not match a line that shares one word', () => {
    expect(findRepeat('Call Sam', [open('Call Dana')])).toBeUndefined();
  });

  it('ignores case, accents and punctuation', () => {
    const todo = open('Café order: seed');
    expect(findRepeat('cafe ORDER seed', [todo])).toBe(todo);
  });

  it('allows one extra word in the line and not two', () => {
    const todo = open('Price Android work');
    expect(findRepeat('Price Android work soon', [todo])).toBe(todo);
    expect(findRepeat('Price Android work soon please', [todo])).toBeUndefined();
  });

  it('allows the todo to hold more words than the line', () => {
    const todo = open('Price the Android work for the church');
    expect(findRepeat('Price Android work', [todo])).toBe(todo);
  });

  it('never matches a done or dropped todo', () => {
    expect(findRepeat('Price Android work', [{ state: 'done', title: 'Price Android work' }, { state: 'dropped', title: 'Price Android work' }])).toBeUndefined();
  });

  it('takes the one sharing the most words', () => {
    const better = open('Price Android work now');
    expect(findRepeat('Price Android work now', [open('Price Android'), better])).toBe(better);
  });

  it('breaks a tie by fewer words the line lacks, then by list order', () => {
    const short = open('Price Android work');
    expect(findRepeat('Price Android work', [open('Price Android work today'), short])).toBe(short);

    const first = open('Price Android work');
    expect(findRepeat('Price Android work', [first, open('Android price work')])).toBe(first);
  });

  it('matches nothing for an empty line or no todos', () => {
    expect(findRepeat('', [open('Price Android work')])).toBeUndefined();
    expect(findRepeat('Price Android work', [])).toBeUndefined();
  });
});

describe('the repeat comment', () => {
  it('knows a repeat by its kind', () => {
    expect(REPEAT_KIND).toBe('repeat');
    expect(isRepeat({ kind: 'repeat' })).toBe(true);
    expect(isRepeat({ kind: '' })).toBe(false);
  });

  it('counts the ask and each repeat', () => {
    expect(timesAsked({ comments: [] })).toBe(1);
    expect(timesAsked({ comments: [{ kind: '' }, { kind: 'repeat' }, { kind: 'repeat' }] })).toBe(3);
  });

  it('says who asked and where, as far as it is known', () => {
    expect(repeatBody({ askedBy: { name: 'Dana' }, meeting: 'Fernhill weekly' })).toBe('Asked again by Dana in Fernhill weekly.');
    expect(repeatBody({ askedBy: { name: 'Dana' } })).toBe('Asked again by Dana.');
    expect(repeatBody({ meeting: 'Fernhill weekly' })).toBe('Asked again in Fernhill weekly.');
    expect(repeatBody({})).toBe('Asked again.');
    expect(repeatBody()).toBe('Asked again.');
  });
});
