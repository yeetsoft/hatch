import { describe, expect, it } from 'vitest';
import { UNASSIGNED, assigneeToken } from './assignee';
import { boardSearch, quote } from './boardSearch';
import { DEFAULT_FILTER } from './filter';
import type { Assignee, IssueCard } from '../types';

/* Only what boardSearch reads is on these: the rest of an IssueCard is not its business. */
const card = (over: Partial<IssueCard> = {}): IssueCard =>
  ({ key: 'AER-1', parentKey: null, assignee: null, ...over }) as IssueCard;

const ada: Assignee = { kind: 'person', id: 'p-ada', name: 'Ada Lovelace' };
const cards = [card({ key: 'AER-12' }), card({ key: 'AER-13', parentKey: 'AER-12' }), card({ key: 'AER-2', assignee: ada })];

const filter = (over: Partial<typeof DEFAULT_FILTER> = {}) => ({ ...DEFAULT_FILTER, ...over });
const search = (over: Partial<typeof DEFAULT_FILTER> = {}, board = cards, fold: number | null = null) =>
  boardSearch(filter(over), board, fold);

describe('quote', () => {
  it('puts a backslash before an inner quote and an inner backslash', () => {
    expect(quote('plain')).toBe('"plain"');
    expect(quote('say "hi"')).toBe('"say \\"hi\\""');
    expect(quote('a\\b')).toBe('"a\\\\b"');
  });
});

describe('boardSearch', () => {
  it('writes nothing for a filter that is not set', () => {
    expect(search()).toEqual({ q: '', left: [] });
  });

  it('writes the project bare', () => {
    expect(search({ project: 'AER' }).q).toBe('project = AER');
  });

  it('writes no clause for every type, one type bare, and some in a list', () => {
    expect(search({ types: ['ambition', 'epic', 'reflection', 'brainstorm', 'screening', 'shaping', 'work', 'story', 'task', 'bug'] }).q).toBe('');
    expect(search({ types: ['bug'] }).q).toBe('type = bug');
    // In ISSUE_TYPES order, whatever order they were chosen in.
    expect(search({ types: ['task', 'bug'] }).q).toBe('type in (task, bug)');
    expect(search({ types: ['bug', 'epic'] }).q).toBe('type in (epic, bug)');
  });

  it('writes no clause for none of the types, which has nothing to open', () => {
    expect(search({ types: [] }).q).toBe('');
  });

  it('writes words as one title clause, quoted', () => {
    expect(search({ query: '  wildcard   cert ' }).q).toBe('title ~ "wildcard cert"');
  });

  it('quotes a word holding a quote or a backslash', () => {
    expect(search({ query: 'say "hi" a\\b' }).q).toBe('title ~ "say \\"hi\\" a\\\\b"');
  });

  it('writes a key a card carries as the key or its children, in the card\'s case', () => {
    expect(search({ query: 'aer-12' }).q).toBe('(key = AER-12 or parent = AER-12)');
    expect(search({ query: ' AER-12 ' }).q).toBe('(key = AER-12 or parent = AER-12)');
  });

  it('writes a key that is only a parent the same way', () => {
    const board = [card({ key: 'AER-99', parentKey: 'FIL-7' })];
    expect(search({ query: 'fil-7' }, board).q).toBe('(key = FIL-7 or parent = FIL-7)');
  });

  it('falls to words for a key no card carries', () => {
    expect(search({ query: 'AER-404' }).q).toBe('title ~ "AER-404"');
  });

  it('drops a term with no letter or digit', () => {
    expect(search({ query: 'wildcard - ! cert' }).q).toBe('title ~ "wildcard cert"');
  });

  it('keeps a term in any script', () => {
    expect(search({ query: 'zertifikat überprüfen' }).q).toBe('title ~ "zertifikat überprüfen"');
  });

  it('writes no clause for a box of only such terms', () => {
    expect(search({ query: ' - ... ' }).q).toBe('');
  });

  it('writes no assignee clause for everybody, empty for the unassigned', () => {
    expect(search({ assignee: '' }).q).toBe('');
    expect(search({ assignee: UNASSIGNED }).q).toBe('assignee is empty');
  });

  it('writes an assignee by the name of the card that carries the token', () => {
    expect(search({ assignee: assigneeToken(ada) }).q).toBe('assignee = "Ada Lovelace"');
  });

  it('writes nothing for an assignee token no card carries', () => {
    expect(search({ assignee: 'person:nobody' }).q).toBe('');
  });

  it('writes the category straight after the types, and nothing for any', () => {
    expect(search({ category: '' }).q).toBe('');
    expect(search({ category: 'bug' }).q).toBe('category = bug');
    expect(search({ category: 'none' }).q).toBe('category = none');
    expect(search({ project: 'AER', types: ['task'], category: 'feature', query: 'cert' }, cards, null).q).toBe(
      'project = AER and type = task and category = feature and title ~ "cert"',
    );
  });

  it('writes one filer as equal and several as a list, quoted', () => {
    expect(search({ filedBy: null }).q).toBe('');
    expect(search({ filedBy: ['Britta Perry'] }).q).toBe('creator = "Britta Perry"');
    expect(search({ filedBy: ['Britta Perry', 'a"b'] }).q).toBe('creator in ("Britta Perry", "a\\"b")');
  });

  it('writes the Done fold, in hours, only when the board has one', () => {
    expect(search({ project: 'AER' }, cards, null).q).toBe('project = AER');
    expect(search({ project: 'AER' }, cards, 48).q).toBe('project = AER and (closed is empty or closed >= -48h)');
  });

  it('joins every clause by and, in order', () => {
    const all = search(
      {
        project: 'AER',
        types: ['task', 'bug'],
        query: 'cert',
        assignee: assigneeToken(ada),
        filedBy: ['Britta Perry'],
        contributions: 'only',
      },
      cards,
      48,
    );
    expect(all.q).toBe(
      'project = AER and type in (task, bug) and title ~ "cert" and assignee = "Ada Lovelace" ' +
        'and creator = "Britta Perry" and contribution is not empty ' +
        'and (closed is empty or closed >= -48h)',
    );
  });

  it('names what it cannot say, in order', () => {
    expect(search({}).left).toEqual([]);
    expect(search({ needsPerson: true }).left).toEqual(['needs-person']);
  });

  it('leaves what it names out of the query', () => {
    expect(search({ needsPerson: true }).q).toBe('');
  });

  it('writes Contributions as a clause, and leaves nothing behind for it', () => {
    expect(search({ contributions: 'only' })).toEqual({ q: 'contribution is not empty', left: [] });
    expect(search({ contributions: 'hidden' })).toEqual({ q: 'contribution is empty', left: [] });
    expect(search({ contributions: 'all' })).toEqual({ q: '', left: [] });
  });

  it('puts the contribution clause after creator and before the Done fold', () => {
    const q = search({ project: 'AER', filedBy: ['Britta Perry'], contributions: 'only' }, cards, 48).q;
    expect(q).toBe(
      'project = AER and creator = "Britta Perry" and contribution is not empty ' +
        'and (closed is empty or closed >= -48h)',
    );
  });
});
