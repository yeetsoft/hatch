import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ReportScheduleFields } from './ReportScheduleFields';
import { ReportScheduleForm } from './ReportScheduleDialog';
import { ReportToolbar } from './ReportToolbar';
import { DEFAULT_FIELDS, type RowFields } from '../lib/reportSchedule';
import type { Project } from '../types';

/* No DOM runner: a static render shows each piece before its read lands. What the dialog does with
   the rooms is the driver case's to check. */

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const NOW = new Date('2027-01-20T12:00:00Z');

const fields = (room: string, over: Partial<RowFields> = {}) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ReportScheduleFields
        roomId={7}
        room={room}
        value={{ ...DEFAULT_FIELDS, ticked: true, ...over }}
        onChange={() => {}}
        zone="Europe/Berlin"
        now={NOW}
      />
    </MemoryRouter>,
  );

describe("one room's schedule fields", () => {
  it('has Every, On, At and Written for', () => {
    const out = fields('#spotlite-updates');

    expect(out).toContain('>Every<');
    expect(out).toContain('>On<');
    expect(out).toContain('>At<');
    expect(out).toContain('>Written for<');
    expect(out).toContain('2 weeks');
    expect(out).toContain('Friday');
    expect(out).toContain('value="09:00"');
  });

  it('starts on Client', () => {
    expect(fields('#a')).toMatch(/aria-pressed="true">Client</);
  });

  it('names every control for its room, so a screen reader says whose time it is', () => {
    const out = fields('#spotlite-updates');

    expect(out).toContain('aria-label="Every, #spotlite-updates"');
    expect(out).toContain('aria-label="On, #spotlite-updates"');
    expect(out).toContain('aria-label="At, #spotlite-updates"');
    expect(out).toContain('aria-label="Written for, #spotlite-updates"');
  });

  it('has a tick to attach the PDF, named for its room and off by default', () => {
    const out = fields('#spotlite-updates');

    expect(out).toContain('Attach the PDF, for people in the room who cannot sign in to Hatch');
    expect(out).toMatch(/<input type="checkbox" aria-label="Attach the PDF, #spotlite-updates"(?![^>]*checked)/);
  });

  it('shows the tick on where the schedule attaches the PDF', () => {
    expect(fields('#a', { attachPdf: true })).toMatch(/aria-label="Attach the PDF, #a"[^>]*checked=""/);
  });

  it('says the Slack app needs files:write, with a link to the docs on the PDF', () => {
    const out = fields('#a');

    expect(out).toContain('<code>files:write</code>');
    expect(out).toContain('href="/docs/hatch-in-slack#the-pdf"');
  });

  it('says it is working the next post out, in a line announced when it changes', () => {
    const out = fields('#a');

    expect(out).toMatch(/role="status"/);
    expect(out).toMatch(/aria-live="polite"/);
    expect(out).toContain('Next post: working it out');
  });
});

const project = { id: 1, key: 'SPO', name: 'Spotlite', color: null, icon: null, logoUpdatedAt: null } as Project;

describe('the dialog before its read lands', () => {
  const out = renderToStaticMarkup(
    <MemoryRouter>
      <ReportScheduleForm projects={[project]} isScoped now={NOW} onClose={() => {}} />
    </MemoryRouter>,
  );

  it('is headed for Slack, names the scope, and links the Chat screen', () => {
    expect(out).toContain('Post this report to Slack');
    expect(out).toContain('The Spotlite report, as it stands when each post goes out');
    expect(out).toMatch(/<a href="\/chat"[^>]*>Chat screen<\/a>/);
    expect(out).toContain('a room carrying Spotlite is listed here.');
  });

  it('says times are in the reader\'s zone and the switches are untouched', () => {
    expect(out).toContain('Times are in your own time zone.');
    expect(out).toContain('switches are untouched');
  });

  it('has Cancel, Post one now and Save, the last two off until the rooms are read, and no PDF tick', () => {
    expect(out).toContain('>Cancel<');
    expect(/<button[^>]*disabled[^>]*>(<[^>]*>)*Post one now/.test(out)).toBe(true);
    expect(/<button[^>]*disabled[^>]*>(<[^>]*>)*Save/.test(out)).toBe(true);
    expect(out).not.toMatch(/Attach the PDF/);
  });
});

describe('the Share menu', () => {
  const toolbar = (onSchedule?: () => void) =>
    renderToStaticMarkup(
      <ReportToolbar covering="2w" reader="client" onCovering={() => {}} onReader={() => {}} link={() => ''} onSchedule={onSchedule} />,
    );

  it('names the schedule only for a person who may set one', () => {
    expect(toolbar(() => {})).toContain('Post to Slack on a schedule');
    expect(toolbar()).not.toContain('Post to Slack on a schedule');
    expect(toolbar()).toContain('Copy link');
  });
});
