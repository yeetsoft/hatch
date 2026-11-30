import { describe, expect, it, vi } from 'vitest';
import { setIssueBudget } from '../api/client';
import type { IssueBudget } from '../types';
import {
  barFraction,
  budgetDraft,
  budgetRequest,
  holdsLine,
  percentSpent,
  rowBudgetLine,
  spentWords,
  unpricedLine,
  writeBudget,
} from './budget';

vi.mock('../api/client', () => ({ setIssueBudget: vi.fn() }));

const budget = (budgetUsd: number | null, spentUsd: number): IssueBudget => ({
  budgetUsd,
  spentUsd,
  unpricedSessions: 0,
  spent: budgetUsd !== null && spentUsd >= budgetUsd,
});

describe('budgetDraft', () => {
  it('is empty for no budget', () => {
    expect(budgetDraft(null)).toBe('');
  });

  it('is the amount itself', () => {
    expect(budgetDraft(250)).toBe('250');
    expect(budgetDraft(12.5)).toBe('12.5');
  });
});

describe('budgetRequest', () => {
  it('trims the draft', () => {
    expect(budgetRequest(' 250 ')).toBe('250');
  });

  it('trims whitespace alone down to blank, which clears', () => {
    expect(budgetRequest('   ')).toBe('');
  });
});

describe('percentSpent', () => {
  it('rounds to a whole percent', () => {
    expect(percentSpent(budget(100, 41.4))).toBe(41);
    expect(percentSpent(budget(100, 41.5))).toBe(42);
  });

  it('is null with no budget', () => {
    expect(percentSpent(budget(null, 12))).toBeNull();
  });

  it('is 0 before anything is spent', () => {
    expect(percentSpent(budget(100, 0))).toBe(0);
  });

  it('reads over 100 once overspent', () => {
    expect(percentSpent(budget(100, 130))).toBe(130);
  });
});

describe('barFraction', () => {
  it('is the percent while under budget', () => {
    expect(barFraction(budget(100, 41))).toBe(41);
  });

  it('stops at 100 when overspent', () => {
    expect(barFraction(budget(100, 130))).toBe(100);
  });

  it('is 0 with no budget', () => {
    expect(barFraction(budget(null, 12))).toBe(0);
  });
});

describe('rowBudgetLine', () => {
  it('is the percent spent against a budget', () => {
    expect(rowBudgetLine(budget(100, 41))).toBe('41% spent');
  });

  it('is 0% before anything is spent', () => {
    expect(rowBudgetLine(budget(100, 0))).toBe('0% spent');
  });

  it('is the dollars spent where there is no budget', () => {
    expect(rowBudgetLine(budget(null, 12.5))).toBe('$12.50 spent');
    expect(rowBudgetLine(budget(null, 0))).toBe('$0 spent');
  });

  it('says the budget is used up, with the percent over 100, once it is spent', () => {
    expect(rowBudgetLine(budget(50, 52))).toBe('Budget used up: 104% spent');
    expect(rowBudgetLine(budget(50, 50))).toBe('Budget used up: 100% spent');
  });

  it('says only that the budget is used up where there is no percent to give', () => {
    expect(rowBudgetLine({ budgetUsd: 0, spentUsd: 0, unpricedSessions: 0, spent: true })).toBe('Budget used up');
  });

  it('leaves out the sessions that carried no price', () => {
    expect(rowBudgetLine({ ...budget(100, 41), unpricedSessions: 3 })).toBe('41% spent');
  });
});

describe('holdsLine', () => {
  it('is the drawing line', () => {
    expect(holdsLine(41, 1, 6)).toBe('41% spent, for 1 of 6 capabilities');
  });
});

describe('unpricedLine', () => {
  it('is null when every session was priced', () => {
    expect(unpricedLine(0)).toBeNull();
  });

  it('is singular at one', () => {
    expect(unpricedLine(1)).toBe('1 session carried no price, so this reads as at least that much.');
  });

  it('is plural past one', () => {
    expect(unpricedLine(3)).toBe('3 sessions carried no price, so this reads as at least that much.');
  });
});

describe('writeBudget', () => {
  it('calls setIssueBudget once with the trimmed amount and answers null', async () => {
    vi.mocked(setIssueBudget).mockResolvedValueOnce({} as never);

    await expect(writeBudget('HA-5', ' 250 ')).resolves.toBeNull();

    expect(setIssueBudget).toHaveBeenCalledTimes(1);
    expect(setIssueBudget).toHaveBeenCalledWith('HA-5', '250');
  });

  it('sends a blank amount to clear it', async () => {
    vi.mocked(setIssueBudget).mockResolvedValueOnce({} as never);

    await writeBudget('HA-5', '');

    expect(setIssueBudget).toHaveBeenLastCalledWith('HA-5', '');
  });

  it('answers the server refusal sentence instead of throwing', async () => {
    vi.mocked(setIssueBudget).mockRejectedValueOnce(new Error('a budget is a positive number of dollars, to the cent - not "abc"'));

    await expect(writeBudget('HA-5', 'abc')).resolves.toBe('a budget is a positive number of dollars, to the cent - not "abc"');
  });
});

describe('spentWords', () => {
  it('says what was spent against the budget', () => {
    expect(spentWords(budget(30, 12.5))).toBe('$12.50 of $30.00');
  });

  it('says what was spent where there is no budget', () => {
    expect(spentWords(budget(null, 12.5))).toBe('$12.50');
  });

  it('reads as a floor where a session carried no price', () => {
    expect(spentWords({ ...budget(30, 12.5), unpricedSessions: 2 })).toBe('At least $12.50 of $30.00');
  });
});
