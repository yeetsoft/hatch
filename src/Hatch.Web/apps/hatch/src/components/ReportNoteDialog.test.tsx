import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ReportNoteForm } from './ReportNoteDialog';
import type { Project } from '../types';

/* No DOM runner, so a static render shows the dialog before its read lands: the
   box is empty and no stored note is known. What it does with the stored note
   is the driver case's to check. */

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const project = (id: number, name: string) =>
  ({ id, key: name.slice(0, 3).toUpperCase(), name, color: null, icon: null, logoUpdatedAt: null }) as Project;

const NOW = new Date(2026, 10, 29, 12, 0);

const form = (projects: Project[], projectId: number | null) =>
  renderToStaticMarkup(
    <ReportNoteForm projects={projects} projectId={projectId} from={null} now={NOW} onClose={() => {}} onSaved={() => {}} />,
  );

describe('the note dialog', () => {
  it('has a box, a count against the bound, Save and Cancel', () => {
    const html = form([project(1, 'Alpha')], 1);

    expect(html).toContain('<textarea');
    expect(html).toContain('0 of 1000');
    expect(html).toContain('>Save<');
    expect(html).toContain('>Cancel<');
  });

  it('offers Clear note only where a note is stored, which a first draw does not know', () => {
    expect(form([project(1, 'Alpha')], 1)).not.toContain('Clear note');
  });

  it('has no Save to press before a project is chosen', () => {
    const html = form([project(1, 'Alpha'), project(2, 'Beta')], null);

    expect(/<button[^>]*disabled[^>]*>Save/.test(html)).toBe(true);
  });

  it('draws the picker where several projects are in scope and none is named', () => {
    const html = form([project(1, 'Alpha'), project(2, 'Beta')], null);

    expect(html).toContain('hatch-project-chooser');
    expect(html).toContain('Alpha');
    expect(html).toContain('Beta');
  });

  it('draws no picker for the one project, or for the one it is told', () => {
    expect(form([project(1, 'Alpha')], null)).not.toContain('hatch-project-chooser');
    expect(form([project(1, 'Alpha'), project(2, 'Beta')], 2)).not.toContain('hatch-project-chooser');
  });
});
