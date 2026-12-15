import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MomentField } from './MomentField';
import { fromInputs } from '../lib/schedule';

const noop = () => {};

const render = (value: string | null) =>
  renderToStaticMarkup(<MomentField label="Due" value={value} onChange={noop} />);

/** The readback paragraph's text, or null where none was drawn. */
const readback = (html: string) => html.match(/<p class="hatch-moment-readback"[^>]*>([^<]*)<\/p>/)?.[1] ?? null;

describe('MomentField readback', () => {
  it('draws nothing while the date is empty, and the time stays disabled', () => {
    const html = render(null);

    expect(html).not.toContain('hatch-moment-readback');
    expect(html).toMatch(/<input[^>]*type="time"[^>]*disabled/);
  });

  it('reads a date-only value back in words, without a time', () => {
    const text = readback(render('2027-08-15'));

    expect(text).toContain('August');
    expect(text).toContain('2027');
    expect(text).toContain('Sunday');
    expect(text).not.toMatch(/\bat\b/);
  });

  it('appends the time when one was given', () => {
    const text = readback(render(fromInputs({ date: '2026-12-15', time: '17:00' })));

    expect(text).toContain('December');
    expect(text).toMatch(/5:00|17:00/);
  });

  it('says the time is optional, visibly', () => {
    expect(render(null)).toContain('hatch-moment-sub">Time (optional)<');
  });

  it('names the group after the field, so a screen reader knows which date it is', () => {
    expect(render(null)).toContain('role="group" aria-label="Due"');
  });
});

describe('MomentField west of UTC', () => {
  const was = process.env.TZ;

  beforeAll(() => {
    process.env.TZ = 'America/Los_Angeles';
  });

  afterAll(() => {
    if (was === undefined) delete process.env.TZ;
    else process.env.TZ = was;
  });

  it('still reads 2027-08-15 as the 15th, not the day before', () => {
    // A runtime that ignores TZ would pass the check below for nothing, so
    // fail loudly instead.
    expect(new Date(2027, 7, 15).getTimezoneOffset()).toBeGreaterThan(0);

    const text = readback(render('2027-08-15'));

    expect(text).toContain('Sunday');
    expect(text).not.toContain('Saturday');
    expect(text).toContain('15');
  });
});
