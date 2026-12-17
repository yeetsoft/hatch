import { describe, expect, it } from 'vitest';
import { retriesRead } from './readRetry';

describe('retriesRead', () => {
  it('retries a GET that threw', () => {
    expect(retriesRead('GET', { threw: true })).toBe(true);
  });

  it.each([502, 503, 504])('retries a GET answered %i', (status) => {
    expect(retriesRead('GET', { status })).toBe(true);
  });

  it.each([200, 204, 400, 401, 403, 404, 409, 500, 501])('does not retry a GET answered %i', (status) => {
    expect(retriesRead('GET', { status })).toBe(false);
  });

  it.each(['POST', 'PUT', 'PATCH', 'DELETE'])('never retries a %s', (method) => {
    expect(retriesRead(method, { threw: true })).toBe(false);
    expect(retriesRead(method, { status: 502 })).toBe(false);
    expect(retriesRead(method, { status: 503 })).toBe(false);
    expect(retriesRead(method, { status: 504 })).toBe(false);
  });

  it('reads the method in any case', () => {
    expect(retriesRead('get', { status: 503 })).toBe(true);
  });

  it('does not retry a read the caller cancelled', () => {
    expect(retriesRead('GET', { threw: true }, true)).toBe(false);
    expect(retriesRead('GET', { status: 503 }, true)).toBe(false);
  });
});
