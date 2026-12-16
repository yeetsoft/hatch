import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { DEFAULT_TRAINS_SECONDS, keepEqual, readTrains } from './useTrains';
import type { Train, TrainElection, TrainsRead } from '../types';

const NO_ELECTION: TrainElection = {
  runners: [],
  watch: { watching: false, sentence: '', headKey: null, readySince: null, lastPassedOver: null, lastPassedOverAt: null, nextPassOverAt: null, passOvers: 0, boundSeconds: 600 },
  press: { may: true, refusal: null },
};

const train = (project: string, next = 'Next.'): Train => ({
  project,
  lamp: 'waiting',
  next,
  landsOnTrunk: false,
  approvedCount: 1,
  trunks: [],
  driver: { name: 'Jeff', lastHeardAt: null, lastAct: null, nextInLine: null, lastWords: null },
  approved: [],
  review: [],
  reviewCount: 0,
  boards: [],
  election: NO_ELECTION,
});

const read = (trains: Train[]): TrainsRead => ({ trains, bounds: { runnerGoneSeconds: 90, watchSeconds: 600, shareSeconds: 5 }, tests: [] });

const visible = { visibilityState: 'visible', addEventListener: () => {}, removeEventListener: () => {} };

describe('readTrains', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  const start = (get: () => Promise<TrainsRead>, everyMs = 5000) => {
    const onRead = vi.fn();
    const onFail = vi.fn();
    const reader = readTrains({ get, everyMs, onRead, onFail, doc: visible });
    return { reader, onRead, onFail };
  };

  it('reads on open, then at the pace it was given', async () => {
    const get = vi.fn().mockResolvedValue(read([train('OPS')]));
    start(get);
    expect(get).toHaveBeenCalledTimes(1);

    await vi.advanceTimersByTimeAsync(4999);
    expect(get).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);
    expect(get).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(5000);
    expect(get).toHaveBeenCalledTimes(3);
  });

  it('defaults to five seconds', () => {
    expect(DEFAULT_TRAINS_SECONDS).toBe(5);
  });

  it('stops reading on close, and drops the read still on its way', async () => {
    let resolve: (r: TrainsRead) => void = () => {};
    const get = vi.fn().mockImplementation(() => new Promise<TrainsRead>((r) => (resolve = r)));
    const { reader, onRead } = start(get);

    reader.stop();
    resolve(read([train('OPS')]));
    await vi.advanceTimersByTimeAsync(20_000);

    expect(onRead).not.toHaveBeenCalled();
    expect(get).toHaveBeenCalledTimes(1);
  });

  it('tells a failure and nothing else, so the last picture stands', async () => {
    const get = vi.fn().mockResolvedValueOnce(read([train('OPS')])).mockRejectedValueOnce(new Error('down'));
    const { onRead, onFail } = start(get);
    await vi.advanceTimersByTimeAsync(0);
    expect(onRead).toHaveBeenCalledTimes(1);

    await vi.advanceTimersByTimeAsync(5000);
    expect(onFail).toHaveBeenCalledTimes(1);
    expect(onFail.mock.calls[0][0]).toContain('down');
    expect(onRead).toHaveBeenCalledTimes(1);
  });

  it('lets the caller read again at once', async () => {
    const get = vi.fn().mockResolvedValue(read([]));
    const { reader } = start(get);
    await reader.load();
    expect(get).toHaveBeenCalledTimes(2);
  });

  it('drops an older answer that lands after a newer one', async () => {
    const resolvers: ((r: TrainsRead) => void)[] = [];
    const get = vi.fn().mockImplementation(() => new Promise<TrainsRead>((r) => resolvers.push(r)));
    const { reader, onRead } = start(get);
    void reader.load();

    resolvers[1](read([train('NEW')]));
    await vi.advanceTimersByTimeAsync(0);
    resolvers[0](read([train('OLD')]));
    await vi.advanceTimersByTimeAsync(0);

    expect(onRead).toHaveBeenCalledTimes(1);
    expect(onRead.mock.calls[0][0].trains[0].project).toBe('NEW');
  });
});

describe('keepEqual', () => {
  it('keeps the same object when the read\'s JSON equals the last', () => {
    const last = read([train('OPS'), train('AER')]);
    expect(keepEqual(last, JSON.parse(JSON.stringify(last)))).toBe(last);
  });

  it('takes the first read as it is', () => {
    const first = read([train('OPS')]);
    expect(keepEqual(null, first)).toBe(first);
  });

  it('keeps the objects of the projects that did not change', () => {
    const last = read([train('OPS'), train('AER')]);
    const next = read([train('OPS'), train('AER', 'Changed.')]);
    const kept = keepEqual(last, JSON.parse(JSON.stringify(next)));

    expect(kept.trains[0]).toBe(last.trains[0]);
    expect(kept.trains[1]).not.toBe(last.trains[1]);
    expect(kept.trains[1].next).toBe('Changed.');
  });
});
