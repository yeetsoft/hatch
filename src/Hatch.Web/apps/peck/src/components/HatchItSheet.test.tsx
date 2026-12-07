import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { choiceKey, readChoice } from '../lib/hatchItChoice';
import { filingOf, HatchItForm, NO_PROJECTS_WORDS, SENDS_WORDS } from './HatchItSheet';

const projects = [
  { key: 'GARDEN', name: 'Garden beds' },
  { key: 'SHED', name: 'Shed' },
];

const form = (overrides: Partial<Parameters<typeof HatchItForm>[0]> = {}) =>
  renderToStaticMarkup(
    <HatchItForm
      projects={projects}
      project=""
      type="epic"
      title="Buy seed"
      description="Beans and peas"
      todoDescription="Beans and peas"
      onProject={() => {}}
      onType={() => {}}
      onTitle={() => {}}
      onDescription={() => {}}
      onSubmit={() => {}}
      {...overrides}
    />,
  );

const button = (markup: string) => markup.match(/<button[^>]*>Hatch it<\/button>/)![0];

describe('<HatchItForm>', () => {
  it('has a labelled project, type, title and description', () => {
    const markup = form();

    for (const label of ['Project', 'Type', 'Title', 'Description']) expect(markup).toContain(`<span class="peck-field-label">${label}</span>`);
    expect(markup).toMatch(/<select[^>]*name="project"/);
    expect(markup).toMatch(/<select[^>]*name="type"/);
    expect(markup).toMatch(/<input[^>]*name="title"[^>]*value="Buy seed"/);
    expect(markup).toMatch(/<textarea[^>]*name="description"/);
    expect(markup).toContain('Beans and peas</textarea>');
  });

  it('starts the project on Choose a project, empty, until one is chosen, and offers each kept project by name and key', () => {
    const markup = form();

    expect(markup).toContain('<option value="" selected="">Choose a project</option>');
    expect(markup).toContain('>Garden beds (GARDEN)</option>');
    expect(markup).toContain('>Shed (SHED)</option>');
  });

  it('leaves out Choose a project once a project is chosen, and selects it', () => {
    const markup = form({ project: 'SHED' });

    expect(markup).not.toContain('Choose a project');
    expect(markup).toContain('<option value="SHED" selected="">');
  });

  it('offers the four types, with the one given selected', () => {
    const markup = form({ type: 'bug' });

    for (const type of ['epic', 'story', 'task', 'bug']) expect(markup).toContain(`>${type}</option>`);
    expect(markup).toContain('<option value="bug" selected="">bug</option>');
  });

  it('says what leaves the list: the title and the description, and nothing else, and never offers a list', () => {
    const markup = form();

    expect(markup).toContain(SENDS_WORDS);
    expect(markup).not.toMatch(/name="list"/);
  });

  it('keeps the button off until a project is chosen and the title has something in it', () => {
    expect(button(form())).toContain('disabled=""');
    expect(button(form({ project: 'GARDEN', title: '   ' }))).toContain('disabled=""');
    expect(button(form({ project: 'GARDEN' }))).not.toContain('disabled=""');
  });

  it('says there is no project to file into, and keeps the button off, where none is kept', () => {
    const markup = form({ projects: [] });

    expect(markup).toContain(NO_PROJECTS_WORDS);
    expect(button(markup)).toContain('disabled=""');
    expect(markup).toMatch(/<select[^>]*name="project"[^>]*disabled=""/);
  });

  it('says nothing about it while the phone has not yet read the projects', () => {
    expect(form({ projects: undefined })).not.toContain(NO_PROJECTS_WORDS);
  });
});

describe('filingOf', () => {
  const base = { project: 'GARDEN', type: 'story', title: 'Buy seed', description: '', todoDescription: undefined as string | undefined };

  it('sends nothing while no project is chosen', () => {
    expect(filingOf({ ...base, project: '' })).toBeNull();
  });

  it('sends nothing for a blank title, whatever else is filled in', () => {
    expect(filingOf({ ...base, title: '' })).toBeNull();
    expect(filingOf({ ...base, title: ' \n ', description: 'Notes' })).toBeNull();
  });

  it('sends the project, the type and the trimmed title', () => {
    expect(filingOf({ ...base, title: '  Buy seed ' })).toEqual({ project: 'GARDEN', type: 'story', title: 'Buy seed' });
  });

  it('leaves the description out where the phone does not know the todo’s notes and the person typed none', () => {
    const sent = filingOf(base);

    expect(sent).not.toBeNull();
    expect('description' in sent!).toBe(false);
    expect('description' in filingOf({ ...base, description: '  \n' })!).toBe(false);
  });

  it('sends what the person typed where the phone does not know the todo’s notes', () => {
    expect(filingOf({ ...base, description: ' Beans ' })).toMatchObject({ description: 'Beans' });
  });

  it('sends the description where the phone knows the todo’s notes, even if the person emptied it', () => {
    expect(filingOf({ ...base, todoDescription: 'Beans', description: 'Beans' })).toMatchObject({ description: 'Beans' });
    expect(filingOf({ ...base, todoDescription: 'Beans', description: '' })).toMatchObject({ description: '' });
    expect(filingOf({ ...base, todoDescription: '', description: '' })).toMatchObject({ description: '' });
  });
});

describe('what the sheet starts from', () => {
  const store = new Map<string, string>();
  const original = Object.getOwnPropertyDescriptor(globalThis, 'localStorage');

  beforeEach(() => {
    store.clear();
    Object.defineProperty(globalThis, 'localStorage', {
      configurable: true,
      value: { getItem: (key: string) => store.get(key) ?? null, setItem: (key: string, value: string) => void store.set(key, value) },
    });
  });

  afterEach(() => {
    if (original) Object.defineProperty(globalThis, 'localStorage', original);
    else delete (globalThis as { localStorage?: unknown }).localStorage;
  });

  const offered = projects.map((one) => one.key);

  it('is no project, and epic, the first time', () => {
    expect(readChoice('garden', offered)).toEqual({ project: null, type: 'epic' });
  });

  it('is the project and type last filed into for the list', () => {
    store.set(choiceKey('garden'), JSON.stringify({ project: 'SHED', type: 'task' }));

    expect(readChoice('garden', offered)).toEqual({ project: 'SHED', type: 'task' });
    expect(readChoice('other', offered)).toEqual({ project: null, type: 'epic' });
  });

  it('is no project where the remembered one is no longer offered', () => {
    store.set(choiceKey('garden'), JSON.stringify({ project: 'GONE', type: 'bug' }));

    expect(readChoice('garden', offered)).toEqual({ project: null, type: 'bug' });
  });
});
