import { describe, expect, it } from 'vitest';
import { minutesFromWait, questionWaitsSentence, waitFromMinutes } from './questionWaits';

describe('waitFromMinutes', () => {
  it('opens at the largest unit that divides the minutes', () => {
    expect(waitFromMinutes(1440, 'hours')).toEqual({ amount: '1', unit: 'days' });
    expect(waitFromMinutes(2880, 'hours')).toEqual({ amount: '2', unit: 'days' });
    expect(waitFromMinutes(60, 'days')).toEqual({ amount: '1', unit: 'hours' });
    expect(waitFromMinutes(90, 'days')).toEqual({ amount: '90', unit: 'minutes' });
    expect(waitFromMinutes(1, 'days')).toEqual({ amount: '1', unit: 'minutes' });
  });

  it('opens an empty wait blank, at the unit its box starts in', () => {
    expect(waitFromMinutes(null, 'hours')).toEqual({ amount: '', unit: 'hours' });
    expect(waitFromMinutes(undefined, 'days')).toEqual({ amount: '', unit: 'days' });
  });
});

describe('minutesFromWait', () => {
  it('turns each unit into minutes', () => {
    expect(minutesFromWait({ amount: '5', unit: 'minutes' })).toBe(5);
    expect(minutesFromWait({ amount: '1', unit: 'hours' })).toBe(60);
    expect(minutesFromWait({ amount: ' 2 ', unit: 'days' })).toBe(2880);
  });

  it('reads a blank box as never', () => {
    expect(minutesFromWait({ amount: '', unit: 'hours' })).toBeNull();
    expect(minutesFromWait({ amount: '   ', unit: 'days' })).toBeNull();
  });

  it('rounds float noise off', () => {
    expect(minutesFromWait({ amount: '1.1', unit: 'hours' })).toBe(66);
    expect(minutesFromWait({ amount: '0.1', unit: 'days' })).toBe(144);
  });

  it('sends what is not a whole number of minutes as 0, for the server to refuse', () => {
    expect(minutesFromWait({ amount: 'soon', unit: 'hours' })).toBe(0);
    expect(minutesFromWait({ amount: '1.5', unit: 'minutes' })).toBe(0);
    expect(minutesFromWait({ amount: 'Infinity', unit: 'days' })).toBe(0);
  });

  it('keeps a value outside the server bounds outside them, without sending a huge number', () => {
    expect(minutesFromWait({ amount: '31', unit: 'days' })).toBe(43201);
    expect(minutesFromWait({ amount: '99999999', unit: 'days' })).toBe(43201);
    expect(minutesFromWait({ amount: '-5', unit: 'days' })).toBe(-1);
    expect(minutesFromWait({ amount: '0', unit: 'hours' })).toBe(0);
    expect(minutesFromWait({ amount: '30', unit: 'days' })).toBe(43200);
  });
});

describe('questionWaitsSentence', () => {
  it('reads both waits', () => {
    expect(questionWaitsSentence(60, 1440, 'build')).toBe(
      'An easy question waits 1 hour and a hard one 1 day, then the work is built.',
    );
    expect(questionWaitsSentence(90, 2880, 'merge')).toBe(
      'An easy question waits 90 minutes and a hard one 2 days, then the work is built and merged.',
    );
  });

  it('reads one wait and says what the other kind does', () => {
    expect(questionWaitsSentence(60, null, 'build')).toBe(
      'An easy question waits 1 hour, then the work is built. A hard one waits for a person.',
    );
    expect(questionWaitsSentence(null, 1440, 'merge')).toBe(
      'A hard question waits 1 day, then the work is built and merged. An easy one waits for a person.',
    );
  });

  it('reads no wait', () => {
    expect(questionWaitsSentence(null, null, null)).toBe('Questions wait for a person.');
    expect(questionWaitsSentence(undefined, undefined, undefined)).toBe('Questions wait for a person.');
  });
});
