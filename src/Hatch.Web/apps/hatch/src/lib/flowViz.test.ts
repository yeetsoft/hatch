import { beforeEach, describe, expect, it, vi } from 'vitest';
import { getBoard, getBoardTrimmed, getQueue } from '../api/client';
import { boardLoader, getFlowBoard, readFlowBoard } from './flowViz';
import type { Board, QueueEntry } from '../types';

vi.mock('../api/client', () => ({ getBoard: vi.fn(), getBoardTrimmed: vi.fn(), getQueue: vi.fn() }));

const board: Board = { statuses: [], issues: [] };
const queue: QueueEntry[] = [];

describe('readFlowBoard', () => {
  it('lands both reads in one answer', async () => {
    const result = await readFlowBoard(
      () => Promise.resolve(board),
      () => Promise.resolve(queue),
    );

    expect(result.issues).toBe(board.issues);
    expect(result.queue).toBe(queue);
    expect(result.queueError).toBeNull();
  });

  it('still lands the board, with queue null, when the queue read fails', async () => {
    const result = await readFlowBoard(
      () => Promise.resolve(board),
      () => Promise.reject(new Error('the queue refused')),
    );

    expect(result.issues).toBe(board.issues);
    expect(result.queue).toBeNull();
    expect(result.queueError).toBe('the queue refused');
  });

  it('still throws when the board read fails', async () => {
    await expect(
      readFlowBoard(
        () => Promise.reject(new Error('the board refused')),
        () => Promise.resolve(queue),
      ),
    ).rejects.toThrow('the board refused');
  });
});

describe('getFlowBoard', () => {
  it('reads the queue with no runner, with takers, with no descriptions', async () => {
    vi.mocked(getBoard).mockResolvedValueOnce(board);
    vi.mocked(getQueue).mockResolvedValueOnce(queue);

    await getFlowBoard();

    expect(getQueue).toHaveBeenCalledWith(null, true, false);
  });
});

describe('boardLoader', () => {
  beforeEach(() => vi.clearAllMocks());

  it('reads the limited board with the queue beside it when the queue is wanted', async () => {
    vi.mocked(getBoardTrimmed).mockResolvedValueOnce(board);
    vi.mocked(getQueue).mockResolvedValueOnce(queue);

    const result = await boardLoader(true, new Set())();

    expect(getBoardTrimmed).toHaveBeenCalledWith([]);
    expect(getBoard).not.toHaveBeenCalled();
    expect(getQueue).toHaveBeenCalledWith(null, true, false);
    expect((result as { queue?: QueueEntry[] | null }).queue).toBe(queue);
  });

  it('reads the limited board alone when it is not', async () => {
    vi.mocked(getBoardTrimmed).mockResolvedValueOnce(board);

    await boardLoader(false, new Set())();

    expect(getBoardTrimmed).toHaveBeenCalledWith([]);
    expect(getQueue).not.toHaveBeenCalled();
  });

  it('asks for the columns that were pressed, and only those', async () => {
    vi.mocked(getBoardTrimmed).mockResolvedValue(board);
    vi.mocked(getQueue).mockResolvedValue(queue);

    await boardLoader(false, new Set([7]))();
    expect(getBoardTrimmed).toHaveBeenLastCalledWith([7]);

    await boardLoader(true, new Set([9, 7]))();
    expect(getBoardTrimmed).toHaveBeenLastCalledWith([7, 9]);
  });

  it('gives the same function for the same ids, in any order, from a fresh set', () => {
    expect(boardLoader(false, new Set([8, 7]))).toBe(boardLoader(false, new Set([7, 8])));
    expect(boardLoader(true, new Set([8, 7]))).toBe(boardLoader(true, new Set([7, 8])));
    expect(boardLoader(false, new Set())).toBe(boardLoader(false, new Set()));
  });

  it('gives another function for another set, or for the queue', () => {
    expect(boardLoader(false, new Set([7]))).not.toBe(boardLoader(false, new Set([8])));
    expect(boardLoader(false, new Set([7]))).not.toBe(boardLoader(false, new Set()));
    expect(boardLoader(false, new Set([7]))).not.toBe(boardLoader(true, new Set([7])));
  });
});

describe('boardLoader, asking about parked cards', () => {
  beforeEach(() => vi.clearAllMocks());

  it('passes the mode to the read, with the queue or without it', async () => {
    vi.mocked(getBoardTrimmed).mockResolvedValue(board);
    vi.mocked(getQueue).mockResolvedValue(queue);

    await boardLoader(false, new Set([3]), 'counts')();
    expect(getBoardTrimmed).toHaveBeenLastCalledWith([3], 'counts');

    await boardLoader(true, new Set([3]), 'cards')();
    expect(getBoardTrimmed).toHaveBeenLastCalledWith([3], 'cards');
  });

  it('gives another function for another mode, and the same for the same one', () => {
    expect(boardLoader(false, new Set(), 'counts')).toBe(boardLoader(false, new Set(), 'counts'));
    expect(boardLoader(false, new Set(), 'counts')).not.toBe(boardLoader(false, new Set(), 'cards'));
    expect(boardLoader(false, new Set(), 'counts')).not.toBe(boardLoader(false, new Set()));
  });
});
