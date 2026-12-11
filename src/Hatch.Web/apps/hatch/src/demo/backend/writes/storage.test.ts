/* A reload shows the frozen sample again, so a write must leave nothing
   behind: not in `localStorage`, `sessionStorage`, IndexedDB, and not on the
   network. Each of those is replaced with an object whose every member throws,
   every write is made, and none of them may throw. */

import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { installDemoBackend } from '../install';

const NAMES = ['localStorage', 'sessionStorage', 'indexedDB'] as const;

/** An object that throws at whatever is done to it. */
function tripwire(name: string): object {
  const fail = (what: string): never => {
    throw new Error(`The demo touched ${name} (${what}).`);
  };
  return new Proxy(
    {},
    {
      get: (_target, property) => fail(`read ${String(property)}`),
      set: (_target, property) => fail(`set ${String(property)}`),
      has: () => fail('has'),
      deleteProperty: (_target, property) => fail(`delete ${String(property)}`),
      ownKeys: () => fail('keys'),
      defineProperty: () => fail('define'),
      getOwnPropertyDescriptor: () => fail('describe'),
    },
  );
}

const kept = new Map<string, PropertyDescriptor | undefined>();
let restore: () => void = () => {};
let reached = 0;

beforeEach(() => {
  reached = 0;
  for (const name of NAMES) {
    kept.set(name, Object.getOwnPropertyDescriptor(globalThis, name));
    Object.defineProperty(globalThis, name, { value: tripwire(name), configurable: true, writable: true });
  }
  restore = installDemoBackend({
    now: new Date('2031-03-14T09:30:00Z'),
    realFetch: () => {
      reached += 1;
      return Promise.reject(new Error('the network was reached'));
    },
  });
});

afterEach(() => {
  restore();
  for (const name of NAMES) {
    const was = kept.get(name);
    if (was === undefined) Reflect.deleteProperty(globalThis, name);
    else Object.defineProperty(globalThis, name, was);
  }
});

async function send(method: string, path: string, body: unknown): Promise<number> {
  const res = await fetch(path, { method, body: JSON.stringify(body), headers: { 'Content-Type': 'application/json' } });
  return res.status;
}

describe('the demo\'s writes', () => {
  it('touch no storage and no network', async () => {
    const writes: [string, string, unknown][] = [
      ['POST', '/api/issues/CAFE-38/move', { statusId: 5, fromStatusId: 4 }],
      ['PATCH', '/api/issues/CAFE-6', { title: 'Changed', description: '- [x] done' }],
      ['POST', '/api/issues/CAFE-6/comments', { body: 'Hello' }],
      ['POST', '/api/issues', { projectId: 1, type: 'task', title: 'New' }],
      ['POST', '/api/lists/OPEN/todos', { title: 'Pulled', filedFromKey: 'CAFE-6' }],
      ['POST', '/api/issues/CAFE-1/capabilities', { statement: 'a', howToTell: 'b' }],
      ['PATCH', '/api/issues/CAFE-1/capabilities/1', { statement: 'c' }],
      ['PUT', '/api/issues/CAFE-1/capabilities/order', { ids: [5, 4, 3, 2, 1, 6] }],
      ['DELETE', '/api/issues/CAFE-1/capabilities/6', undefined],
      ['PUT', '/api/issues/CAFE-2/serves', { capabilityIds: [1] }],
      ['POST', '/api/projects', { key: 'ZZ' }],
      ['POST', '/api/issues/CAFE-6/comments', { body: '' }],
    ];
    for (const [method, path, body] of writes) {
      expect(await send(method, path, body), `${method} ${path}`).toBeLessThan(500);
    }
    expect(reached).toBe(0);
  });

  it('is only a trap if it is armed: the stand-ins do throw', () => {
    for (const name of NAMES) {
      expect(() => Reflect.get(Reflect.get(globalThis, name), 'getItem'), name).toThrow();
    }
  });
});
