import { describe, expect, it } from 'vitest';
import { routeOf } from './route';

describe('routeOf', () => {
  it('is a list route for /peck/lists/{key}', () => {
    expect(routeOf('/peck/lists/FERN')).toEqual({ kind: 'list', key: 'FERN' });
  });

  it('takes a trailing slash', () => {
    expect(routeOf('/peck/lists/FERN/')).toEqual({ kind: 'list', key: 'FERN' });
  });

  it('decodes the key', () => {
    expect(routeOf('/peck/lists/F%20E')).toEqual({ kind: 'list', key: 'F E' });
  });

  it('keeps a key it cannot decode, rather than fail the whole route', () => {
    expect(routeOf('/peck/lists/%E0')).toEqual({ kind: 'list', key: '%E0' });
  });

  it('is home for the plain address', () => {
    expect(routeOf('/peck/')).toEqual({ kind: 'home' });
    expect(routeOf('/peck')).toEqual({ kind: 'home' });
  });

  it('is home for a path deeper than a list, for now', () => {
    expect(routeOf('/peck/lists/FERN/todos/1')).toEqual({ kind: 'home' });
  });

  it('is home for an empty key', () => {
    expect(routeOf('/peck/lists/')).toEqual({ kind: 'home' });
  });

  it('is home for a path outside Peck', () => {
    expect(routeOf('/other/lists/FERN')).toEqual({ kind: 'home' });
  });
});
