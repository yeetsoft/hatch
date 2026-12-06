import { afterEach, describe, expect, it } from 'vitest';
import type { Stretch } from '../keep';
import { focusToResume, forgetLaunch, takeLaunchFocus } from './launchFocus';

const open: Stretch = { list: 'FERN', todo: 'TODO-3', startedAt: 1, banked: 0 };

afterEach(() => forgetLaunch());

describe('focusToResume', () => {
  it('names the list and the todo of a stretch left open', () => {
    expect(focusToResume({ stretch: open, already: false })).toEqual({ list: 'FERN', todo: 'TODO-3' });
  });

  it('names nothing where no stretch is open', () => {
    expect(focusToResume({ stretch: undefined, already: false })).toBeNull();
  });

  it('names nothing once this launch has gone to focus', () => {
    expect(focusToResume({ stretch: open, already: true })).toBeNull();
  });
});

describe('takeLaunchFocus', () => {
  it('goes to focus once in a launch, and not again, as when the person comes back to the list', () => {
    expect(takeLaunchFocus(open)).toEqual({ list: 'FERN', todo: 'TODO-3' });
    expect(takeLaunchFocus(open)).toBeNull();
  });

  it('is not used up by a read that found nothing', () => {
    expect(takeLaunchFocus(undefined)).toBeNull();
    expect(takeLaunchFocus(open)).not.toBeNull();
  });

  it('goes again after a fresh launch', () => {
    takeLaunchFocus(open);
    forgetLaunch();

    expect(takeLaunchFocus(open)).not.toBeNull();
  });
});
