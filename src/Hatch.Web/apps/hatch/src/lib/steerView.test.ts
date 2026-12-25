import { describe, expect, it } from 'vitest';
import {
  FILTERS,
  ORDERS,
  PLAIN_VIEW,
  clearNarrowing,
  emptyWords,
  headsShown,
  namesSteer,
  narrowed,
  needsUsed,
  pagesWanted,
  readView,
  sameView,
  toggleFilter,
  treeShown,
  usedDefault,
  usedNames,
  viewQuery,
  viewWords,
  writeView,
} from './steerView';
import type { SteerView } from './steerView';

const address = (search: string) => new URLSearchParams(search);
const view = (over: Partial<SteerView> = {}): SteerView => ({ ...PLAIN_VIEW, ...over });
const numbers = (...names: string[]) => ({ numbers: names.map((name) => ({ name, day: '2027-01-09', value: 1 })) });

describe('the view an address names', () => {
  it('is the plain list where the address says nothing', () => {
    expect(readView(address('scope=AER'))).toEqual(PLAIN_VIEW);
  });

  it('reads every filter together, with a search and an order', () => {
    const read = readView(address('filter=climbing&filter=waiting-on-person&search=%20pager%20&order=cost&desc=true'));

    expect(read).toEqual(view({ filters: ['waiting-on-person', 'climbing'], search: 'pager', order: 'cost', desc: true }));
  });

  it('drops an unknown or repeated word, and reads a bad order as name', () => {
    const read = readView(address('filter=Climbing&filter=climbing&filter=nonsense&order=size&desc=1'));

    expect(read).toEqual(view({ filters: ['climbing'] }));
  });

  it('reads used only with much used at rest', () => {
    expect(readView(address('used=visits')).used).toBe('');
    expect(readView(address('filter=much-used-at-rest&used=visits')).used).toBe('visits');
  });

  it('is written with the defaults left out, keeping the scope and the side', () => {
    expect(writeView(address('scope=AER&view=steer&filter=at-rest&pages=4'), PLAIN_VIEW, 1).toString()).toBe(
      'scope=AER&view=steer',
    );
    expect(writeView(address('scope=AER'), view({ filters: ['climbing'], used: 'visits', desc: true }), 3).toString()).toBe(
      'scope=AER&filter=climbing&desc=true&pages=3',
    );
    expect(writeView(address(''), view({ filters: ['much-used-at-rest'], used: 'visits' }), 1).toString()).toBe(
      'filter=much-used-at-rest&used=visits',
    );
  });

  it('never writes more pages than a link reads', () => {
    expect(writeView(address(''), PLAIN_VIEW, 40).get('pages')).toBe('25');
  });

  it('asks the read for the view alone', () => {
    expect(viewQuery(view({ search: 'pager duty', order: 'moved' }))).toBe('search=pager+duty&order=moved');
    expect(viewQuery(PLAIN_VIEW)).toBe('');
  });

  it('reads back what it writes', () => {
    const full = view({ filters: ['at-rest', 'much-used-at-rest'], used: 'sales & more', search: 'a+b', order: 'goal', desc: true });

    expect(readView(address(viewQuery(full)))).toEqual(full);
  });

  it('knows whether the address says anything about the list', () => {
    expect(namesSteer(address('scope=AER&view=steer'))).toBe(false);
    for (const search of ['filter=x', 'used=a', 'search=a', 'order=name', 'desc=true', 'pages=2']) {
      expect(namesSteer(address(search)), search).toBe(true);
    }
  });

  it('reads 1 to 25 pages', () => {
    expect(pagesWanted(address(''))).toBe(1);
    expect(pagesWanted(address('pages=3'))).toBe(3);
    expect(pagesWanted(address('pages=900'))).toBe(25);
    for (const search of ['pages=0', 'pages=-2', 'pages=2.5', 'pages=many', 'pages=']) {
      expect(pagesWanted(address(search)), search).toBe(1);
    }
  });
});

describe('changing a view', () => {
  it('turns a filter on and off, keeping the bar\u2019s order', () => {
    const one = toggleFilter(PLAIN_VIEW, 'at-rest');
    const two = toggleFilter(one, 'climbing');

    expect(two.filters).toEqual(['climbing', 'at-rest']);
    expect(toggleFilter(two, 'climbing').filters).toEqual(['at-rest']);
  });

  it('drops the number as much used at rest goes off', () => {
    const used = view({ filters: ['much-used-at-rest'], used: 'visits' });

    expect(toggleFilter(used, 'much-used-at-rest')).toEqual(PLAIN_VIEW);
  });

  it('clears the narrowing and keeps the order', () => {
    const full = view({ filters: ['much-used-at-rest'], used: 'visits', search: 'a', order: 'cost', desc: true });

    expect(clearNarrowing(full)).toEqual(view({ order: 'cost', desc: true }));
  });

  it('is narrowed by a filter or a search, not by an order', () => {
    expect(narrowed(view({ order: 'cost', desc: true }))).toBe(false);
    expect(narrowed(view({ filters: ['climbing'] }))).toBe(true);
    expect(narrowed(view({ search: 'a' }))).toBe(true);
  });

  it('holds filters as a set', () => {
    expect(sameView(view({ filters: ['at-rest', 'climbing'] }), view({ filters: ['climbing', 'at-rest'] }))).toBe(true);
    expect(sameView(view({ order: 'cost' }), view({ order: 'cost', desc: true }))).toBe(false);
  });
});

describe('the words of a view', () => {
  it('labels seven filters and five orders', () => {
    expect(FILTERS.map((f) => f.label)).toEqual([
      'Waiting on me',
      'Climbing',
      'Waiting to climb',
      'At rest',
      'Proposals',
      'Started by agents',
      'Much used at rest',
    ]);
    expect(ORDERS.map((o) => o.value)).toEqual(['name', 'level', 'goal', 'cost', 'moved']);
  });

  it('says the filters and the search', () => {
    expect(viewWords(view({ filters: ['climbing', 'waiting-on-person'], search: 'pager' }))).toBe(
      'Waiting on me, Climbing, search "pager"',
    );
    expect(viewWords(view({ order: 'cost' }))).toBe('');
  });

  it('says what matched nothing, and the proposals that wait where they were asked for', () => {
    expect(emptyWords(view({ filters: ['climbing'] }), 3)).toBe('No area matches Climbing.');
    expect(emptyWords(view({ filters: ['has-proposal'] }), 0)).toBe('No area matches Proposals.');
    expect(emptyWords(view({ filters: ['has-proposal'] }), 1)).toBe('No area matches. 1 proposal is waiting.');
    expect(emptyWords(view({ filters: ['has-proposal'] }), 4)).toBe('No area matches. 4 proposals are waiting.');
  });
});

describe('the number that counts as use', () => {
  it('is needed only where much used at rest has none', () => {
    expect(needsUsed(view({ filters: ['much-used-at-rest'] }))).toBe(true);
    expect(needsUsed(view({ filters: ['much-used-at-rest'], used: 'visits' }))).toBe(false);
    expect(needsUsed(PLAIN_VIEW)).toBe(false);
  });

  it('is the name most rows hold, ties by alphabet', () => {
    expect(usedDefault([numbers('visits', 'sales'), numbers('visits'), {}])).toBe('visits');
    expect(usedDefault([numbers('visits', 'sales')])).toBe('sales');
    expect(usedDefault([numbers(), {}])).toBeNull();
    expect(usedDefault([])).toBeNull();
  });

  it('counts a row once for a name', () => {
    expect(usedDefault([numbers('b', 'b', 'b'), numbers('a'), numbers('a')])).toBe('a');
  });

  it('collects the names seen, and keeps the list where nothing is new', () => {
    const seen = usedNames([numbers('visits'), numbers('sales')], []);

    expect(seen).toEqual(['sales', 'visits']);
    expect(usedNames([numbers('sales')], seen)).toBe(seen);
    expect(usedNames([numbers('orders')], seen)).toEqual(['orders', 'sales', 'visits']);
  });
});

describe('the shape of the rows', () => {
  it('draws a tree only for the whole list in name order', () => {
    expect(treeShown(PLAIN_VIEW)).toBe(true);
    expect(treeShown(view({ desc: true }))).toBe(false);
    expect(treeShown(view({ order: 'level' }))).toBe(false);
    expect(treeShown(view({ search: 'a' }))).toBe(false);
    expect(treeShown(view({ filters: ['at-rest'] }))).toBe(false);
  });

  it('heads the projects only in name order', () => {
    expect(headsShown(view({ filters: ['at-rest'], desc: true }))).toBe(true);
    expect(headsShown(view({ order: 'cost' }))).toBe(false);
  });
});
