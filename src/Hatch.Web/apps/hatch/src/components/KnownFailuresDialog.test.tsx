import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { KnownFailuresForm, KnownFailuresList } from './KnownFailuresDialog';
import type { KnownFailure, Project } from '../types';

/* No DOM runner, so a static render shows the list with the failures it is
   handed and the form before its read lands. Retire and Record are the client
   tests' and the driver case's to check. */

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const NOW = new Date('2026-12-14T12:00:00Z');
const daysBefore = (days: number) => new Date(NOW.getTime() - days * 86_400_000).toISOString();

const failure = (over: Partial<KnownFailure> = {}): KnownFailure => ({
  id: 1,
  name: 'Suite.Slow',
  summary: 'Times out on a cold cache.',
  where: 'Suite.Tests',
  evidence: 'Run 12 and run 14',
  confirmedBy: 'Ada',
  confirmedAt: daysBefore(3),
  retiredBy: null,
  retiredAt: null,
  retiredNote: null,
  ...over,
});

const list = (failures: KnownFailure[], showRetired = false, retiring: number | null = null) =>
  renderToStaticMarkup(<KnownFailuresList failures={failures} showRetired={showRetired} now={NOW} retiring={retiring} />);

describe('the list', () => {
  it('draws every field of a failure', () => {
    const html = list([failure()]);

    expect(html).toContain('<code>Suite.Slow</code>');
    expect(html).toContain('>Suite.Tests<');
    expect(html).toContain('Times out on a cold cache.');
    expect(html).toContain('Run 12 and run 14');
    expect(html).toContain('Confirmed by Ada, 3 days ago');
    expect(html).toContain('>Retire<');
  });

  it('marks only a record confirmed 90 days ago or more as possibly stale', () => {
    expect(list([failure({ confirmedAt: daysBefore(89) })])).not.toContain('Possibly stale');
    expect(list([failure({ confirmedAt: daysBefore(90) })])).toContain('Possibly stale');
  });

  it('draws no where line for a record with none', () => {
    expect(list([failure({ where: null })])).not.toContain('Suite.Tests');
  });

  it('keeps a retired record out of sight until it is asked for', () => {
    const retired = failure({ id: 2, name: 'Old.Flake', retiredBy: 'Bo', retiredAt: daysBefore(2), retiredNote: 'Fixed upstream.' });

    expect(list([failure(), retired])).not.toContain('Old.Flake');

    const html = list([failure(), retired], true);
    expect(html).toContain('Old.Flake');
    expect(html).toContain('Retired by Bo, 2 days ago: Fixed upstream.');
  });

  it('gives a retired record no Retire button and never a stale mark', () => {
    const retired = failure({ confirmedAt: daysBefore(400), retiredBy: 'Bo', retiredAt: daysBefore(2), retiredNote: null });
    const html = list([retired], true);

    expect(html).not.toContain('>Retire<');
    expect(html).not.toContain('Possibly stale');
    expect(html).toContain('Retired by Bo, 2 days ago');
  });

  it('opens a note box with Retire and Leave it on the record being retired', () => {
    const html = list([failure()], false, 1);

    expect(html).toContain('<textarea');
    expect(html).toContain('0 of 300');
    expect(html).toContain('>Leave it<');
    expect(html).toContain('>Retire<');
  });

  it('says there are none, whether the list is empty or holds only retired records', () => {
    expect(list([])).toContain('No known failures.');
    expect(list([failure({ retiredBy: 'Bo', retiredAt: daysBefore(1) })])).toContain('No known failures.');
  });

  it('draws text as text, never as markup', () => {
    const html = list([failure({ summary: '<img src=x onerror=alert(1)>' })]);

    expect(html).not.toContain('<img');
    expect(html).toContain('&lt;img');
  });
});

describe('the form', () => {
  const project = { id: 4, key: 'ALP', name: 'Alpha' } as Project;
  const form = () => renderToStaticMarkup(<KnownFailuresForm project={project} onClose={() => {}} onChanged={() => {}} />);

  it('offers Record, with its four fields and the re-confirm hint, before the read lands', () => {
    const html = form();

    expect(html).toContain('Record a failure');
    expect(html).toContain('>Name<');
    expect(html).toContain('>Where<');
    expect(html).toContain('>Summary<');
    expect(html).toContain('>Evidence<');
    expect(html).toContain('re-confirmed');
    expect(html).toContain('>Close<');
  });

  it('has no Record to press until the required fields are filled', () => {
    expect(/<button[^>]*disabled[^>]*>Record/.test(form())).toBe(true);
  });
});
