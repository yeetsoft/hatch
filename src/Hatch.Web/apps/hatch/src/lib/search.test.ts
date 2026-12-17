import { describe, expect, it } from 'vitest';
import {
  EMPTY_SEARCH,
  SEARCH_MODES,
  SEARCH_PAGE,
  SEARCH_ROUTE_MAX,
  behindTooltip,
  bulkRedirectPath,
  carriedLine,
  countLine,
  hasMore,
  headTick,
  isSearching,
  loadAllPages,
  matchedWords,
  readBulk,
  readFromBoard,
  readLeft,
  previousTitlesShown,
  readingLine,
  readSearch,
  scrubbedProjectId,
  searchPath,
  searchCsvHref,
  searchRequest,
  statusPath,
  tickedLine,
  withBulk,
  writeSearch,
  type SearchFilters,
} from './search';

function params(entries: Record<string, string>): URLSearchParams {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(entries)) params.set(key, value);
  return params;
}

describe('readSearch', () => {
  it('reads an empty params as the empty filter', () => {
    expect(readSearch(params({}))).toEqual(EMPTY_SEARCH);
  });

  it('reads q as typed, not trimmed', () => {
    expect(readSearch(params({ q: '  needle  ' })).q).toBe('  needle  ');
  });

  it('reads a positive integer projectId as itself', () => {
    expect(readSearch(params({ projectId: '12' })).projectId).toBe('12');
  });

  it.each(['0', '-1', '1.5', 'abc'])('reads an invalid projectId %s as empty', (raw) => {
    expect(readSearch(params({ projectId: raw })).projectId).toBe('');
  });

  it('reads a leading-zero projectId as empty', () => {
    expect(readSearch(params({ projectId: '01' })).projectId).toBe('');
  });

  it('reads a positive integer statusId as itself', () => {
    expect(readSearch(params({ statusId: '7' })).statusId).toBe('7');
  });

  it.each(['0', '-1', '1.5', 'abc'])('reads an invalid statusId %s as empty', (raw) => {
    expect(readSearch(params({ statusId: raw })).statusId).toBe('');
  });

  it('reads an unrecognised type as empty', () => {
    expect(readSearch(params({ type: 'nonsense' })).type).toBe('');
  });

  it('reads a recognised type as itself', () => {
    expect(readSearch(params({ type: 'bug' })).type).toBe('bug');
  });

  it.each(['createdFrom', 'createdTo', 'closedFrom', 'closedTo'] as const)(
    'reads a well-formed %s as itself',
    (field) => {
      expect(readSearch(params({ [field]: '2026-03-05' }))[field]).toBe('2026-03-05');
    },
  );

  it('reads 2026-1-1 as empty, not a loosely-formed date', () => {
    expect(readSearch(params({ createdFrom: '2026-1-1' })).createdFrom).toBe('');
  });

  it('reads garbage as empty', () => {
    expect(readSearch(params({ createdFrom: 'garbage' })).createdFrom).toBe('');
  });

  it('reads no mode as Auto', () => {
    expect(readSearch(params({}))).toEqual(EMPTY_SEARCH);
  });

  it('reads mode=text as itself', () => {
    expect(readSearch(params({ mode: 'text' })).mode).toBe('text');
  });

  it('reads mode=hql as itself', () => {
    expect(readSearch(params({ mode: 'hql' })).mode).toBe('hql');
  });

  it.each(['auto', 'HQL', 'nonsense'])('reads mode=%s as Auto', (raw) => {
    expect(readSearch(params({ mode: raw })).mode).toBe('');
  });
});

describe('writeSearch', () => {
  it('omits a blank q', () => {
    expect(writeSearch({ ...EMPTY_SEARCH, q: '' }).has('q')).toBe(false);
  });

  it('omits a whitespace-only q', () => {
    expect(writeSearch({ ...EMPTY_SEARCH, q: '   ' }).has('q')).toBe(false);
  });

  it('writes a full filter in the fixed order', () => {
    const full: SearchFilters = {
      q: 'needle',
      projectId: '1',
      type: 'bug',
      statusId: '2',
      createdFrom: '2026-01-01',
      createdTo: '2026-01-31',
      closedFrom: '2026-02-01',
      closedTo: '2026-02-28',
      mode: 'hql',
    };

    expect([...writeSearch(full).keys()]).toEqual([
      'q',
      'projectId',
      'type',
      'statusId',
      'createdFrom',
      'createdTo',
      'closedFrom',
      'closedTo',
      'mode',
    ]);
  });

  it('round-trips a valid filter through readSearch', () => {
    const full: SearchFilters = {
      q: 'needle',
      projectId: '1',
      type: 'bug',
      statusId: '2',
      createdFrom: '2026-01-01',
      createdTo: '2026-01-31',
      closedFrom: '2026-02-01',
      closedTo: '2026-02-28',
      mode: 'text',
    };

    expect(readSearch(writeSearch(full))).toEqual(full);
  });

  it('omits mode for Auto', () => {
    expect(writeSearch({ ...EMPTY_SEARCH, mode: '' }).has('mode')).toBe(false);
  });

  it('writes mode=text and mode=hql', () => {
    expect(writeSearch({ ...EMPTY_SEARCH, mode: 'text' }).get('mode')).toBe('text');
    expect(writeSearch({ ...EMPTY_SEARCH, mode: 'hql' }).get('mode')).toBe('hql');
  });
});

describe('searchRequest', () => {
  it('always writes limit=50', () => {
    expect(searchRequest(EMPTY_SEARCH, 0).get('limit')).toBe(String(SEARCH_PAGE));
  });

  it('omits offset 0', () => {
    expect(searchRequest(EMPTY_SEARCH, 0).has('offset')).toBe(false);
  });

  it('writes a non-zero offset', () => {
    expect(searchRequest(EMPTY_SEARCH, 50).get('offset')).toBe('50');
  });

  it('sends every scope id, in order, when no project is chosen', () => {
    expect(searchRequest(EMPTY_SEARCH, 0, [3, 7]).getAll('projectId')).toEqual(['3', '7']);
  });

  it('sends only the chosen project, not the scope', () => {
    const chosen = { ...EMPTY_SEARCH, projectId: '7' };
    expect(searchRequest(chosen, 0, [3, 7]).getAll('projectId')).toEqual(['7']);
  });

  it('sends no projectId for no scope and no project', () => {
    expect(searchRequest(EMPTY_SEARCH, 0).has('projectId')).toBe(false);
  });

  it('carries the mode', () => {
    expect(searchRequest({ ...EMPTY_SEARCH, mode: 'hql' }, 0).get('mode')).toBe('hql');
  });
});

describe('searchCsvHref', () => {
  it('points at the CSV route', () => {
    expect(searchCsvHref(EMPTY_SEARCH).startsWith('/api/search.csv?')).toBe(true);
  });

  it('is a blank search with nothing after the question mark', () => {
    expect(searchCsvHref(EMPTY_SEARCH)).toBe('/api/search.csv?');
  });

  it("carries searchRequest's query less limit and offset", () => {
    const filters = { ...EMPTY_SEARCH, q: 'status = Done', mode: 'hql' as const };
    const expected = searchRequest(filters, 0, [3, 7]);
    expected.delete('limit');
    expected.delete('offset');

    expect(searchCsvHref(filters, [3, 7])).toBe(`/api/search.csv?${expected}`);
    expect(searchCsvHref(filters, [3, 7])).not.toMatch(/limit|offset/);
  });

  it('appends each scope id as a repeated projectId', () => {
    expect(searchCsvHref(EMPTY_SEARCH, [3, 7])).toBe('/api/search.csv?projectId=3&projectId=7');
  });

  it('sends a chosen project alone, dropping the scope ids', () => {
    const chosen = { ...EMPTY_SEARCH, projectId: '7' };

    expect(searchCsvHref(chosen, [3, 7])).toBe('/api/search.csv?projectId=7');
  });

  it('carries the mode and a trimmed q', () => {
    const href = searchCsvHref({ ...EMPTY_SEARCH, q: '  status = Done ', mode: 'hql' });
    const params = new URLSearchParams(href.split('?')[1]);

    expect(params.get('q')).toBe('status = Done');
    expect(params.get('mode')).toBe('hql');
  });

  it("writes the fields in writeSearch's order", () => {
    const filters = { ...EMPTY_SEARCH, q: 'x', mode: 'text' as const };

    expect(searchCsvHref(filters)).toBe(`/api/search.csv?${writeSearch(filters)}`);
  });
});

describe('scrubbedProjectId', () => {
  const offered = [{ id: 1 }, { id: 2 }];

  it('keeps a project the facet offers', () => {
    expect(scrubbedProjectId('2', offered)).toBe('2');
  });

  it('scrubs an id for a project outside the scope', () => {
    expect(scrubbedProjectId('3', offered)).toBe('');
  });

  it('scrubs when the facet is hidden for one offered project', () => {
    expect(scrubbedProjectId('1', [{ id: 1 }])).toBe('');
  });

  it('is already empty and stays so', () => {
    expect(scrubbedProjectId('', offered)).toBe('');
  });
});

describe('isSearching', () => {
  it('is false for the empty filter', () => {
    expect(isSearching(EMPTY_SEARCH)).toBe(false);
  });

  it('is false for a whitespace-only q', () => {
    expect(isSearching({ ...EMPTY_SEARCH, q: '   ' })).toBe(false);
  });

  it('is true when any field is set', () => {
    expect(isSearching({ ...EMPTY_SEARCH, projectId: '1' })).toBe(true);
  });

  it('is true for a lone mode, with nothing else set', () => {
    expect(isSearching({ ...EMPTY_SEARCH, mode: 'hql' })).toBe(true);
  });
});

describe('readingLine', () => {
  it('is null for a blank box', () => {
    expect(readingLine(null)).toBeNull();
  });

  it('reads HQL', () => {
    expect(readingLine('hql')).toBe('Read as HQL.');
  });

  it('reads words', () => {
    expect(readingLine('text')).toBe('Read as words.');
  });
});

describe('SEARCH_MODES', () => {
  it('offers Auto, Text and HQL, in that order', () => {
    expect(SEARCH_MODES.map((m) => m.label)).toEqual(['Auto', 'Text', 'HQL']);
  });

  it('Auto is the empty mode', () => {
    expect(SEARCH_MODES[0].value).toBe('');
  });
});

describe('countLine', () => {
  it('reads "0 results" when nothing matched', () => {
    expect(countLine(0, 0)).toBe('0 results');
  });

  it('reads "N of total" otherwise', () => {
    expect(countLine(3, 340)).toBe('3 of 340');
  });
});

describe('tickedLine', () => {
  it('counts the ticks after the results count', () => {
    expect(tickedLine(50, 340, 3)).toBe('50 of 340 · 3 ticked');
    expect(tickedLine(50, 340, 0)).toBe('50 of 340 · 0 ticked');
    expect(tickedLine(5, 5, 5)).toBe('5 of 5 · 5 ticked');
  });
});

describe('headTick', () => {
  it('is clear with none ticked, including with nothing loaded', () => {
    expect(headTick(4, 0)).toBe('clear');
    expect(headTick(0, 0)).toBe('clear');
  });

  it('is mixed with some ticked and all with every loaded hit ticked', () => {
    expect(headTick(4, 2)).toBe('mixed');
    expect(headTick(4, 4)).toBe('all');
  });
});

describe('hasMore', () => {
  it('is false when shown equals total', () => {
    expect(hasMore(50, 50)).toBe(false);
  });

  it('is true when shown is less than total', () => {
    expect(hasMore(50, 51)).toBe(true);
  });
});

describe('matchedWords', () => {
  it('joins multiple matches with a comma', () => {
    expect(matchedWords(['title', 'comment'])).toBe('title, comment');
  });

  it('words work-log as "work log"', () => {
    expect(matchedWords(['work-log'])).toBe('work log');
  });

  it('words previous-title as "previous title", between title and description', () => {
    expect(matchedWords(['title', 'previous-title', 'description'])).toBe('title, previous title, description');
  });

  it('words specification as itself, between description and comment', () => {
    expect(matchedWords(['description', 'specification', 'comment'])).toBe('description, specification, comment');
  });

  it('is empty for no matches', () => {
    expect(matchedWords([])).toBe('');
  });
});

describe('previousTitlesShown', () => {
  it('returns the previous titles, in the given order, when matched includes previous-title', () => {
    const titles = ['Second title', 'First title'];
    expect(previousTitlesShown({ matched: ['previous-title'], previousTitles: titles })).toBe(titles);
  });

  it('is empty when the hit was retitled but matched on title alone', () => {
    expect(previousTitlesShown({ matched: ['title'], previousTitles: ['Old title'] })).toEqual([]);
  });

  it('is empty when matched is empty, even with previous titles present', () => {
    expect(previousTitlesShown({ matched: [], previousTitles: ['Old title'] })).toEqual([]);
  });

  it('is empty when matched includes previous-title but there are no previous titles', () => {
    expect(previousTitlesShown({ matched: ['previous-title'], previousTitles: [] })).toEqual([]);
  });
});

describe('statusPath', () => {
  it('links to the search page filtered by status', () => {
    expect(statusPath(7)).toBe('/search?statusId=7');
  });
});

describe('searchPath', () => {
  it('is null for a blank query', () => {
    expect(searchPath('')).toBeNull();
  });

  it('is null for a whitespace-only query', () => {
    expect(searchPath('   ')).toBeNull();
  });

  it('links to the search page with the query', () => {
    expect(searchPath('ha 99')).toBe('/search?q=ha+99');
  });

  it('trims the query', () => {
    expect(searchPath(' sync bug ')).toBe('/search?q=sync+bug');
  });

  it('encodes a query with special characters rather than splitting it', () => {
    expect(searchPath('a&b=c')).toBe('/search?q=a%26b%3Dc');
  });
});

describe('bulk in the address', () => {
  it('reads only bulk=1 as on', () => {
    expect(readBulk(params({ bulk: '1' }))).toBe(true);
    expect(readBulk(params({}))).toBe(false);
    expect(readBulk(params({ bulk: '0' }))).toBe(false);
    expect(readBulk(params({ bulk: 'true' }))).toBe(false);
  });

  it('is not part of the filter', () => {
    expect(readSearch(params({ bulk: '1' }))).toEqual(EMPTY_SEARCH);
    expect(isSearching(readSearch(params({ bulk: '1' })))).toBe(false);
    expect(searchRequest(readSearch(params({ q: 'x', bulk: '1' })), 0).has('bulk')).toBe(false);
  });

  it('writes bulk=1 last, and takes it off again', () => {
    const on = withBulk(writeSearch({ ...EMPTY_SEARCH, q: 'needle', type: 'bug' }), true);
    expect(on.toString()).toBe('q=needle&type=bug&bulk=1');
    expect(withBulk(on, false).toString()).toBe('q=needle&type=bug');
    expect(withBulk(on, true).toString()).toBe('q=needle&type=bug&bulk=1');
  });

  it('leaves the params it was given alone', () => {
    const before = params({ q: 'x' });
    withBulk(before, true);
    expect(before.toString()).toBe('q=x');
  });
});

describe('searchRequest limit', () => {
  it('asks for a page unless a limit is given', () => {
    expect(searchRequest(EMPTY_SEARCH, 0).get('limit')).toBe(String(SEARCH_PAGE));
    expect(searchRequest(EMPTY_SEARCH, 50, [], 200).get('limit')).toBe('200');
    expect(searchRequest(EMPTY_SEARCH, 50, [], 200).get('offset')).toBe('50');
  });
});

describe('loadAllPages', () => {
  it('has nothing to ask for when everything is loaded', () => {
    expect(loadAllPages(50, 50)).toEqual([]);
    expect(loadAllPages(0, 0)).toEqual([]);
  });

  it('asks for the rest in one request when it fits the route', () => {
    expect(loadAllPages(50, 120)).toEqual([{ offset: 50, limit: 70 }]);
  });

  it('splits at what the route holds', () => {
    expect(loadAllPages(50, 500)).toEqual([
      { offset: 50, limit: SEARCH_ROUTE_MAX },
      { offset: 250, limit: SEARCH_ROUTE_MAX },
      { offset: 450, limit: 50 },
    ]);
  });

  it('stops at 500 where there are more matches', () => {
    const pages = loadAllPages(50, 2000);
    expect(pages.at(-1)).toEqual({ offset: 450, limit: 50 });
    expect(pages.reduce((n, p) => n + p.limit, 50)).toBe(500);
  });

  it('asks for nothing when 500 are already loaded', () => {
    expect(loadAllPages(500, 2000)).toEqual([]);
  });
});

describe('bulkRedirectPath', () => {
  it('opens Search with bulk edit on', () => {
    expect(bulkRedirectPath('')).toBe('/search?bulk=1');
  });

  it('keeps the old address\'s scope and nothing else', () => {
    expect(bulkRedirectPath('?scope=CLO&q=x')).toBe('/search?scope=CLO&bulk=1');
    expect(bulkRedirectPath('?scope=AER,FIL')).toBe('/search?scope=AER%2CFIL&bulk=1');
  });
});

describe('what the board carried', () => {
  it('reads each left, drops the unknown and keeps a repeat once', () => {
    const p = new URLSearchParams('left=blocked&left=nonsense&left=needs-me&left=blocked');
    expect(readLeft(p)).toEqual(['blocked', 'needs-me']);
    expect(readLeft(params({}))).toEqual([]);
  });

  it('reads from=board and nothing else as from the board', () => {
    expect(readFromBoard(params({ from: 'board' }))).toBe(true);
    expect(readFromBoard(params({ from: 'elsewhere' }))).toBe(false);
    expect(readFromBoard(params({}))).toBe(false);
  });

  it('is not part of the filter, so the first change of the search drops it', () => {
    const p = new URLSearchParams('q=x&from=board&left=blocked');
    expect(readSearch(p)).toEqual({ ...EMPTY_SEARCH, q: 'x' });
    expect(writeSearch(readSearch(p)).toString()).toBe('q=x');
    expect(searchRequest(readSearch(p), 0).has('from')).toBe(false);
  });

  it('keeps it through the bulk switch', () => {
    const p = new URLSearchParams('q=x&from=board&left=blocked');
    const on = withBulk(p, true);
    expect(readFromBoard(on)).toBe(true);
    expect(readLeft(on)).toEqual(['blocked']);
  });

  it('says it was carried when nothing stayed behind', () => {
    expect(carriedLine([])).toBe('Carried from the board.');
  });

  it('says what stayed behind, and why', () => {
    expect(carriedLine(['blocked'])).toBe(
      'Carried from the board; Blocked stayed behind, since Search cannot ask the work queue.',
    );
    expect(carriedLine(['needs-me', 'contributions'])).toBe(
      'Carried from the board; Needs me and Contributions stayed behind, since Search cannot ask that yet.',
    );
    expect(carriedLine(['needs-me', 'contributions', 'blocked'])).toBe(
      'Carried from the board; Needs me and Contributions stayed behind, since Search cannot ask that yet; ' +
        'Blocked stayed behind, since Search cannot ask the work queue.',
    );
  });

  it('words the tooltip by reason too', () => {
    expect(behindTooltip([])).toBe('Open these in Search.');
    expect(behindTooltip(['blocked'])).toBe(
      'Open these in Search. Blocked stays behind: Search cannot ask the work queue.',
    );
    expect(behindTooltip(['needs-me'])).toBe('Open these in Search. Needs me stays behind: Search cannot ask that yet.');
    expect(behindTooltip(['needs-me', 'contributions', 'blocked'])).toBe(
      'Open these in Search. Needs me and Contributions stay behind: Search cannot ask that yet. ' +
        'Blocked stays behind: Search cannot ask the work queue.',
    );
  });
});
