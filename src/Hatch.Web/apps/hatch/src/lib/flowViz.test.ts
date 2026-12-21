import { beforeEach, describe, expect, it, vi } from 'vitest';
import { getBoard, getBoardTrimmed, getQueue } from '../api/client';
import { boardLoader, getFlowBoard, getFlowBoardTrimmed, readFlowBoard } from './flowViz';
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

  it('reads the queue with takers when the queue is wanted', async () => {
    vi.mocked(getBoard).mockResolvedValueOnce(board);
    vi.mocked(getQueue).mockResolvedValueOnce(queue);

    const result = await boardLoader(true, true)();

    expect(getQueue).toHaveBeenCalledWith(null, true, false);
    expect((result as { queue?: QueueEntry[] | null }).queue).toBe(queue);
  });

  it('reads the board alone when it is not', async () => {
    vi.mocked(getBoard).mockResolvedValueOnce(board);

    await boardLoader(false, true)();

    expect(getQueue).not.toHaveBeenCalled();
  });

  it('picks each of the four reads', () => {
    expect(boardLoader(false, true)).toBe(getBoard);
    expect(boardLoader(true, true)).toBe(getFlowBoard);
    expect(boardLoader(false, false)).toBe(getBoardTrimmed);
    expect(boardLoader(true, false)).toBe(getFlowBoardTrimmed);
  });

  it('reads the limited board, with the queue beside it, when the flow view is on and nobody pressed Show all', async () => {
    vi.mocked(getBoardTrimmed).mockResolvedValueOnce(board);
    vi.mocked(getQueue).mockResolvedValueOnce(queue);

    await boardLoader(true, false)();

    expect(getBoardTrimmed).toHaveBeenCalledTimes(1);
    expect(getBoard).not.toHaveBeenCalled();
    expect(getQueue).toHaveBeenCalledWith(null, true, false);
  });
});
