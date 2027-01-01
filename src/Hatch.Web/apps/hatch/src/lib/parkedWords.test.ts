import { describe, expect, it } from 'vitest';
import { parkedWords } from './parkedWords';
import type { Parked } from '../types';

const NOW = new Date('2026-12-31T12:00:00Z');
const agoMs = (ms: number) => new Date(NOW.getTime() - ms).toISOString();
const DAY = 86_400_000;
const park = (over: Partial<Parked> = {}): Parked => ({
  pause: 'own',
  from: null,
  since: agoMs(12 * DAY),
  by: 'Cass Nebula',
  ...over,
});
const words = (parked: Parked | null) => parkedWords({ parked, projectKey: 'CAFE' }, NOW);

describe('parkedWords', () => {
  it('is null where the ticket is not parked', () => {
    expect(words(null)).toBeNull();
    expect(parkedWords({ projectKey: 'CAFE' }, NOW)).toBeNull();
  });

  it('says its own pause with the span, who set it, and what brings it back', () => {
    expect(words(park())).toEqual({
      mark: '12d',
      hover: 'Parked 12 days ago by Cass Nebula',
      line: 'Parked 12 days ago by Cass Nebula. Set its priority to bring it back.',
    });
  });

  it('says a ticket above it by key', () => {
    expect(words(park({ pause: 'ancestor', from: 'CAFE-22', by: null }))).toEqual({
      mark: 'with CAFE-22',
      hover: 'Parked with CAFE-22, 12 days ago',
      line: 'Parked with CAFE-22, 12 days ago. Resume CAFE-22 to bring back everything under it, or give this ticket a level of its own to run it alone.',
    });
  });

  it('names no key for a ticket above that the reader may not see', () => {
    const said = words(park({ pause: 'ancestor', from: null, by: null }))!;

    expect(said.mark).toBe('with a ticket above it');
    expect(said.hover).toBe('Parked with a ticket above it, 12 days ago');
    expect(said.line).toBe(
      'Parked with a ticket above it, 12 days ago. Resume that ticket to bring back everything under it, or give this ticket a level of its own to run it alone.',
    );
    expect(JSON.stringify(said)).not.toMatch(/[A-Z]+-\d+/);
  });

  it('says its project, weeks ago', () => {
    expect(words(park({ pause: 'project', by: null, since: agoMs(21 * DAY) }))).toEqual({
      mark: 'with its project',
      hover: 'Parked with project CAFE, 3 weeks ago',
      line: 'Parked with project CAFE, 3 weeks ago. An owner resumes the project.',
    });
  });

  it('appends who set an ancestor or project pause where one is recorded', () => {
    expect(words(park({ pause: 'ancestor', from: 'CAFE-22' }))!.hover).toBe('Parked with CAFE-22, 12 days ago by Cass Nebula');
    expect(words(park({ pause: 'project', since: agoMs(21 * DAY) }))!.hover).toBe(
      'Parked with project CAFE, 3 weeks ago by Cass Nebula',
    );
  });

  it('leaves out "by" where nobody is recorded', () => {
    const said = words(park({ by: null }))!;

    expect(said.hover).toBe('Parked 12 days ago');
    expect(said.line).not.toContain(' by ');
  });

  it('steps the ago phrase: minutes, days, weeks, months', () => {
    const hover = (ms: number) => words(park({ since: agoMs(ms), by: null }))!.hover;
    const mark = (ms: number) => words(park({ since: agoMs(ms), by: null }))!.mark;

    expect(hover(4 * 60_000)).toBe('Parked 4 minutes ago');
    expect(mark(4 * 60_000)).toBe('4m');
    expect(mark(3 * 3_600_000)).toBe('3h');
    expect(hover(14 * DAY)).toBe('Parked 14 days ago');
    expect(hover(15 * DAY)).toBe('Parked 2 weeks ago');
    expect(hover(59 * DAY)).toBe('Parked 8 weeks ago');
    expect(hover(60 * DAY)).toBe('Parked 2 months ago');
    expect(hover(200 * DAY)).toBe('Parked 6 months ago');
    expect(mark(200 * DAY)).toBe('200d');
  });

  describe('what it waits for', () => {
    const Q = 'Has the payments provider approved our account?';

    it('adds the question to the sentence and the line, and keeps the mark as short as it was', () => {
      const said = words(park({ waitsFor: { issueKey: 'CAFE-40', body: Q } }))!;

      expect(said.mark).toBe('12d');
      expect(said.hover).toBe(`Parked 12 days ago by Cass Nebula. Waiting for: ${Q}`);
      expect(said.line).toBe(`Parked 12 days ago by Cass Nebula. Set its priority to bring it back. Waiting for: ${Q}`);
      expect(said.waits).toEqual({
        lead: 'Parked 12 days ago by Cass Nebula. Set its priority to bring it back.',
        label: 'Waiting for:',
        body: Q,
        key: 'CAFE-40',
      });
    });

    it('says it of a pause above, naming the ticket above as it already did', () => {
      const said = words(park({ pause: 'ancestor', from: 'CAFE-22', by: null, waitsFor: { issueKey: 'CAFE-22', body: Q } }))!;

      expect(said.mark).toBe('with CAFE-22');
      expect(said.hover).toBe(`Parked with CAFE-22, 12 days ago. Waiting for: ${Q}`);
    });

    it('says only that it waits where the reader may not see the ticket the question is on', () => {
      const said = words(park({ waitsFor: { issueKey: null, body: null } }))!;

      expect(said.hover).toBe('Parked 12 days ago by Cass Nebula. Waiting for a decision on a ticket you cannot see.');
      expect(said.waits).toMatchObject({ body: null, key: null });
      expect(JSON.stringify(said)).not.toMatch(/[A-Z]+-\d+/);
    });

    it('says nothing more where the ticket waits for nothing', () => {
      expect(words(park({ waitsFor: null }))!.hover).toBe('Parked 12 days ago by Cass Nebula');
      expect(words(park())!.waits).toBeUndefined();
    });

    describe('once answered', () => {
      const A = 'Yes, signed off on the 12th.';

      it('becomes "answered <span>" on the mark, adds the answer to the hover, and sets waits.answered', () => {
        const said = words(park({
          waitsFor: { issueKey: 'CAFE-40', body: Q, answered: { at: agoMs(3 * DAY), by: 'Dev Orrery', body: A } },
        }))!;

        expect(said.mark).toBe('answered 3d');
        expect(said.hover).toBe(`Parked 12 days ago by Cass Nebula. Waiting for: ${Q}. Answered 3 days ago by Dev Orrery: ${A}`);
        expect(said.line).toBe(`Parked 12 days ago by Cass Nebula. Set its priority to bring it back. Waiting for: ${Q}`);
        expect(said.waits).toEqual({
          lead: 'Parked 12 days ago by Cass Nebula. Set its priority to bring it back.',
          label: 'Waiting for:',
          body: Q,
          key: 'CAFE-40',
          answered: `Answered 3 days ago by Dev Orrery: ${A}. It comes back when its pause is lifted.`,
        });
      });

      it('becomes "answered <span>" for an ancestor pause too, not only an own one', () => {
        const said = words(park({
          pause: 'ancestor', from: 'CAFE-22', by: null,
          waitsFor: { issueKey: 'CAFE-22', body: Q, answered: { at: agoMs(3 * DAY), by: 'Dev Orrery', body: A } },
        }))!;

        expect(said.mark).toBe('answered 3d');
      });

      it('gives no name and no answer where the reader may not see the ticket the question is on', () => {
        const said = words(park({
          waitsFor: { issueKey: null, body: null, answered: { at: agoMs(3 * DAY), by: null, body: null } },
        }))!;

        expect(said.mark).toBe('answered 3d');
        expect(said.hover).toBe(
          'Parked 12 days ago by Cass Nebula. Waiting for a decision on a ticket you cannot see. Answered 3 days ago',
        );
        expect(said.waits!.answered).toBe('Answered 3 days ago. It comes back when its pause is lifted.');
        expect(JSON.stringify(said)).not.toMatch(/[A-Z]+-\d+/);
      });
    });
  });
});

describe('parkedWords, with a day to look again', () => {
  const on = '2027-03-03';

  it('adds the day to the hover with no closing stop, and to the line with one', () => {
    expect(words(park({ lookAgainOn: on }))).toEqual({
      mark: '12d',
      hover: 'Parked 12 days ago by Cass Nebula. Look again on 3 March',
      line: 'Parked 12 days ago by Cass Nebula. Set its priority to bring it back. Look again on 3 March.',
      lookAgain: '3 March',
    });
  });

  it('puts the day after the question, with no second stop after a question mark', () => {
    const said = words(park({ lookAgainOn: on, waitsFor: { issueKey: 'CAFE-9', body: 'Is it approved?' } }))!;

    expect(said.hover).toBe('Parked 12 days ago by Cass Nebula. Waiting for: Is it approved? Look again on 3 March');
    expect(said.line).toBe(
      'Parked 12 days ago by Cass Nebula. Set its priority to bring it back. Waiting for: Is it approved? Look again on 3 March.',
    );
  });

  it('adds a stop after a question that has none', () => {
    const said = words(park({ lookAgainOn: on, waitsFor: { issueKey: 'CAFE-9', body: 'Is it approved' } }))!;

    expect(said.hover).toBe('Parked 12 days ago by Cass Nebula. Waiting for: Is it approved. Look again on 3 March');
    expect(said.line.endsWith('Is it approved. Look again on 3 March.')).toBe(true);
  });

  it('says an epic\'s day on a ticket under it', () => {
    expect(words(park({ pause: 'ancestor', from: 'CAFE-22', by: null, lookAgainOn: on }))!.hover).toBe(
      'Parked with CAFE-22, 12 days ago. Look again on 3 March',
    );
  });

  it('says nothing of a day where none is set, or where it is null', () => {
    expect(words(park({ lookAgainOn: null }))).toEqual(words(park()));
    expect(words(park())).not.toHaveProperty('lookAgain');
  });
});
