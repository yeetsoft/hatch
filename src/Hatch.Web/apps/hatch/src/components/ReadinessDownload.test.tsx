import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ReadinessDownloadForm } from './ReadinessDownload';
import { HttpError } from '../lib/errors';
import { allTicked, untick } from '../lib/readinessAreaTicks';
import { PDF_IDLE, PDF_UNREACHED, pressReportPdf } from '../lib/reportPdf';
import type { PdfPress } from '../lib/reportPdf';
import type { ReadinessArea, ReadinessProject } from '../types';

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const area = (id: number, name: string, parentId: number | null = null): ReadinessArea => ({
  id,
  projectId: 1,
  parentId,
  name,
  summary: null,
  level: 3,
  levelName: 'Concept',
  levelStage: 'Concept',
  stops: null,
  capabilities: [],
  levelThen: null,
  movedAt: null,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
});

const aerial: ReadinessProject = {
  id: 1,
  key: 'AER',
  name: 'Aerial',
  areas: [area(10, 'Alerts'), area(11, 'Email alerts', 10), area(20, 'Stations')],
};
const bare: ReadinessProject = { id: 2, key: 'EMP', name: 'Empty', areas: [] };

const noop = () => {};

const form = (
  over: { projects?: ReadinessProject[]; project?: ReadinessProject; written?: 'client' | 'team'; ticked?: ReadonlySet<number>; press?: PdfPress } = {},
) => {
  const project = over.project ?? aerial;
  return renderToStaticMarkup(
    <ReadinessDownloadForm
      projects={over.projects ?? [project]}
      project={project}
      written={over.written ?? 'client'}
      ticked={over.ticked ?? allTicked(project)}
      press={over.press ?? PDF_IDLE}
      day="7 Dec"
      onProject={noop}
      onWritten={noop}
      onTick={noop}
      onDownload={noop}
      onCancel={noop}
    />,
  );
};

const at = (html: string, text: string) => {
  const i = html.indexOf(text);
  expect(i, `${text} is drawn`).toBeGreaterThanOrEqual(0);
  return i;
};

describe('the Download PDF form', () => {
  const html = form();

  it('holds Written for, Areas, the day line, then Download and Cancel, in that order', () => {
    const order = ['Written for', 'Areas', 'What moved: since 7 Dec', 'Cancel', 'Download'].map((t) => at(html, t));

    expect(order).toEqual([...order].sort((a, b) => a - b));
  });

  it('chooses Client, and lets Team be chosen', () => {
    expect(html).toMatch(/aria-pressed="true"[^>]*>Client</);
    expect(form({ written: 'team' })).toMatch(/aria-pressed="true"[^>]*>Team</);
  });

  it('ticks every area, one tick box each, and sets an area under another in', () => {
    expect(html.match(/type="checkbox"/g)).toHaveLength(3);
    expect(html.match(/type="checkbox"[^>]*checked/g)).toHaveLength(3);
    expect(html).toMatch(/hatch-readiness-download__area hatch-readiness-download__area--under"><input[^>]*>Email alerts/);
    expect(html).toMatch(/class="hatch-readiness-download__area"><input[^>]*>Alerts/);
  });

  it('draws an unticked area unticked', () => {
    const out = form({ ticked: untick(aerial, allTicked(aerial), 20) });

    expect(out.match(/type="checkbox"[^>]*checked/g)).toHaveLength(2);
    expect(out).toMatch(/<input type="checkbox"\/>Stations/);
  });

  it('draws the Project select only where the page holds more than one project, ahead of the areas', () => {
    expect(html).not.toContain('Project');
    const two = form({ projects: [aerial, bare] });

    expect(two).toContain('aria-label="Project to download"');
    expect(two).toContain('AER · Aerial');
    expect(two).toContain('EMP · Empty');
    expect(at(two, 'Project')).toBeLessThan(at(two, 'Written for'));
  });

  it('turns Download off with nothing ticked, and not before', () => {
    expect(html).not.toMatch(/<button[^>]*disabled[^>]*>Download</);
    expect(form({ ticked: new Set() })).toMatch(/<button[^>]*disabled[^>]*>Download</);
  });

  it('says a project with no area has none, and offers no file', () => {
    const out = form({ project: bare, ticked: new Set() });

    expect(out).toContain('This project has no area yet.');
    expect(out).toMatch(/<button[^>]*disabled[^>]*>Download</);
  });

  it('reads Preparing. and makes every control wait while the file is made', () => {
    const out = form({ projects: [aerial, bare], press: { preparing: true, refusal: null } });

    expect(out).toMatch(/<button[^>]*disabled[^>]*>Preparing\.</);
    expect(out).toMatch(/<button[^>]*disabled[^>]*>Cancel</);
    expect(out).toMatch(/<select[^>]*disabled/);
    expect(out).toMatch(/<fieldset[^>]*disabled/);
  });

  it('draws a refusal as an alert, with the choices still ticked and Download ready again', () => {
    const out = form({ written: 'team', press: { preparing: false, refusal: 'This server cannot print.' } });

    expect(out).toMatch(/<p class="text-danger" role="alert">This server cannot print\.<\/p>/);
    expect(out.match(/type="checkbox"[^>]*checked/g)).toHaveLength(3);
    expect(out).toMatch(/aria-pressed="true"[^>]*>Team</);
    expect(out).not.toMatch(/<button[^>]*disabled[^>]*>Download</);
  });
});

describe('a press of Download', () => {
  it('ends with the server\'s sentence where the server refused', async () => {
    const presses: PdfPress[] = [];
    const refuse = () => Promise.reject(new HttpError('This server cannot print.', 503));

    await pressReportPdf('/api/readiness.pdf?projectId=1', (p) => presses.push(p), refuse);

    expect(presses).toEqual([
      { preparing: true, refusal: null },
      { preparing: false, refusal: 'This server cannot print.' },
    ]);
  });

  it('ends with a plain sentence where the server never answered', async () => {
    const presses: PdfPress[] = [];

    await pressReportPdf('/x', (p) => presses.push(p), () => Promise.reject(new TypeError('network')));

    expect(presses.at(-1)).toEqual({ preparing: false, refusal: PDF_UNREACHED });
  });

  it('ends idle with no refusal after a file is saved, which is how the dialog knows to close', async () => {
    const presses: PdfPress[] = [];

    await pressReportPdf('/x', (p) => presses.push(p), () => Promise.resolve());

    expect(presses.at(-1)).toEqual(PDF_IDLE);
  });
});
