import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { Capabilities, EpicsInFlight, Serves, type ServableCapabilities } from './IssuePage';
import { CapabilityEditForm } from '../components/CapabilityEditor';
import { DatedAt } from '../components/DatedAt';
import type {
  Capability,
  ChildRollup,
  Issue,
  IssueCard,
  IssueRollup,
  LooseCapability,
  ServedCapability,
  Status,
} from '../types';

/* No DOM runner: both sections are rendered from props, the way
   PlanPage.test.tsx renders EpicCard. Mocked the same way BallotTree.test.tsx
   does - IssuePage.tsx pulls in MarkdownEditor, whose clientLogger import
   reads `window` at module load, which there is none of here. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const statuses = [{ id: 1, name: 'In Review', color: '#3366cc' }] as Status[];

const cards = (found: Partial<IssueCard>[] = []): Map<string, IssueCard> =>
  new Map(
    found.map((i) => [i.key as string, { key: i.key, type: 'epic', title: `title ${i.key}`, statusId: 1, ...i } as IssueCard]),
  );

const ambition = { key: 'AER-1', type: 'ambition' } as Issue;
const epic = { key: 'AER-2', type: 'epic' } as Issue;

const capability = (over: Partial<Capability>): Capability => ({
  id: 1,
  position: 1,
  statement: 'statement',
  howToTell: 'how to tell',
  name: null,
  shortName: 'statement',
  createdBy: 'someone',
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
  state: 'not_checked',
  newestVerdict: null,
  servedBy: [],
  ...over,
});

const renderCapabilities = (caps: Capability[] | null, c: Map<string, IssueCard> = cards(), error: string | null = null): string =>
  renderToStaticMarkup(
    <MemoryRouter>
      <Capabilities issue={ambition} cards={c} statuses={statuses} capabilities={caps} error={error} />
    </MemoryRouter>,
  );

const renderServes = (
  serves: ServedCapability[] | null,
  issue: Issue = epic,
  extra: Partial<React.ComponentProps<typeof Serves>> = {},
): string =>
  renderToStaticMarkup(
    <MemoryRouter>
      <Serves issue={issue} serves={serves} {...extra} />
    </MemoryRouter>,
  );

describe('Capabilities', () => {
  it('returns null off an ambition', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <Capabilities issue={epic} cards={cards()} statuses={statuses} capabilities={[capability({})]} error={null} />
      </MemoryRouter>,
    );
    expect(html).toBe('');
  });

  it('says there are none and draws the add command', () => {
    const html = renderCapabilities([]);
    expect(html).toContain('no capabilities');
    expect(html).toContain('hatch capability add AER-1');
  });

  it('names each of the four states by word', () => {
    const html = renderCapabilities([
      capability({ id: 1, position: 1, statement: 'alpha', state: 'holds' }),
      capability({ id: 2, position: 2, statement: 'beta', state: 'does_not_hold' }),
      capability({ id: 3, position: 3, statement: 'gamma', state: 'cannot_tell' }),
      capability({ id: 4, position: 4, statement: 'delta', state: 'not_checked' }),
    ]);
    expect(html).toContain('Holds');
    expect(html).toContain('Does not hold');
    expect(html).toContain('Cannot tell');
    expect(html).toContain('Not checked');
  });

  it('draws rows in array order, not sorted', () => {
    const html = renderCapabilities([
      capability({ id: 1, position: 1, statement: 'zeta' }),
      capability({ id: 2, position: 2, statement: 'alpha' }),
    ]);
    expect(html.indexOf('zeta')).toBeLessThan(html.indexOf('alpha'));
  });

  it('shows the newest verdict for one that has one, and no verdict line for one that has none', () => {
    const html = renderCapabilities([
      capability({
        id: 1,
        state: 'holds',
        newestVerdict: {
          id: 1,
          capabilityId: 1,
          verdict: 'holds',
          lookedAt: 'the tests',
          sha: 'abcdef1234567',
          author: 'nathan',
          at: '2026-01-01T00:00:00Z',
        },
      }),
      capability({ id: 2, position: 2, state: 'not_checked', newestVerdict: null }),
    ]);
    expect(html).toContain('the tests');
    expect(html).toContain('abcdef1');
    expect(html).not.toContain('abcdef1234567');
    expect(html).toContain('by nathan, ');
    expect(html).toContain('dateTime="2026-01-01T00:00:00Z"');
    expect(html).toContain(`>${new Date('2026-01-01T00:00:00Z').toLocaleDateString()}</time>`);
    expect(html).toContain('title="');
  });

  it('draws no date for a capability with no verdict', () => {
    const html = renderCapabilities([capability({ id: 2, state: 'not_checked', newestVerdict: null })]);
    expect(html).toContain('Not checked');
    expect(html).not.toContain('<time');
  });

  it('shows a written name above the statement', () => {
    const html = renderCapabilities([capability({ statement: 'alpha', name: 'Ordering', shortName: 'Ordering' })]);

    expect(html).toContain('<p class="hatch-capability-name">Ordering</p><p>alpha</p>');
  });

  it('says where a placed capability sits, under its statement', () => {
    const html = renderCapabilities([capability({ statement: 'alpha', areaId: 3, areaName: 'Billing', level: 6 })]);

    expect(html).toContain('<p>alpha</p><p class="hatch-capability-area">Billing, TRL 6</p>');
  });

  it('names the area above where it sits in one under another, and says nothing of one in no area', () => {
    const nested = renderCapabilities([
      capability({ statement: 'alpha', areaId: 4, areaName: 'Alerts › Email alerts', level: 6 }),
    ]);
    expect(nested).toContain('Alerts › Email alerts, TRL 6');

    const loose = renderCapabilities([capability({ statement: 'alpha', areaId: null, areaName: null, level: null })]);
    expect(loose).not.toContain('hatch-capability-area');
  });

  it('draws no name line for a capability with none, whatever its short name', () => {
    const html = renderCapabilities([capability({ statement: 'alpha', name: null, shortName: 'stand-in' })]);

    expect(html).not.toContain('hatch-capability-name');
    expect(html).not.toContain('stand-in');
  });

  it('links an epic serving it with its status pill, and bare-keys one with no card', () => {
    const html = renderCapabilities(
      [capability({ servedBy: ['AER-2', 'AER-3'] })],
      cards([{ key: 'AER-2', statusId: 1 }]),
    );
    expect(html).toContain('href="/issues/AER-2"');
    expect(html).toContain('In Review');
    expect(html).toContain('AER-3');
    expect(html).not.toContain('href="/issues/AER-3"');
  });
});

const renderEditable = (
  caps: Capability[] | null,
  opts: { canEdit?: boolean; running?: boolean; specification?: string | null; shapingColumn?: string | null } = {},
): string =>
  renderToStaticMarkup(
    <MemoryRouter>
      <Capabilities
        issue={ambition}
        cards={cards()}
        statuses={statuses}
        capabilities={caps}
        error={null}
        canEdit={opts.canEdit}
        running={opts.running}
        specification={opts.specification}
        shapingColumn={opts.shapingColumn}
      />
    </MemoryRouter>,
  );

describe('Capabilities, editable', () => {
  it('draws no control with canEdit false, as today', () => {
    const html = renderEditable([capability({ id: 1, position: 1, statement: 'alpha' })]);
    expect(html).not.toContain('Edit: alpha');
    expect(html).not.toContain('Remove: alpha');
    expect(html).not.toContain('Move up: alpha');
    expect(html).not.toContain('Move down: alpha');
  });

  it('draws Edit, Remove and Move for each row, the first with no Move up and the last with no Move down', () => {
    const html = renderEditable(
      [capability({ id: 1, position: 1, statement: 'alpha' }), capability({ id: 2, position: 2, statement: 'beta' })],
      { canEdit: true },
    );
    expect(html).toContain('aria-label="Edit: alpha"');
    expect(html).toContain('aria-label="Remove: alpha"');
    expect(html).not.toContain('aria-label="Move up: alpha"');
    expect(html).toContain('aria-label="Move down: alpha"');
    expect(html).toContain('aria-label="Edit: beta"');
    expect(html).toContain('aria-label="Move up: beta"');
    expect(html).not.toContain('aria-label="Move down: beta"');
  });

  it('shows the name and no control with canEdit false', () => {
    const html = renderEditable([capability({ statement: 'alpha', name: 'Ordering' })], { canEdit: false });

    expect(html).toContain('Ordering');
    expect(html).not.toContain('<button');
    expect(html).not.toContain('<input');
  });

  it('opens the add form with an optional name, ahead of the statement, held to 60 characters', () => {
    const html = renderEditable([], { canEdit: true });

    expect(html).toContain('Name (optional, up to 60 characters)');
    const inputs = html.match(/<input[^>]*>/g) ?? [];
    expect(inputs).toHaveLength(3);
    expect(inputs[0]).toContain('aria-label="New capability&#x27;s name, optional, up to 60 characters"');
    expect(inputs[0]).toContain('maxLength="60"');
    expect(inputs[1]).toContain('statement');
  });

  it('draws the add form in place of the CLI command with no capabilities', () => {
    const html = renderEditable([], { canEdit: true });
    expect(html).toContain('Add a capability');
    expect(html).not.toContain('hatch capability add');
  });

  it('draws the add form under the table with capabilities', () => {
    const html = renderEditable([capability({ id: 1 })], { canEdit: true });
    expect(html).toContain('Add a capability');
  });

  it('says a session works out the change once, running', () => {
    const html = renderEditable([capability({ id: 1 })], { canEdit: true, running: true });
    expect(html).toContain('A session will work out what a change does to the epics in flight.');
  });

  it('says nothing about a session when not running', () => {
    const html = renderEditable([capability({ id: 1 })], { canEdit: true, running: false });
    expect(html).not.toContain('A session will work out');
  });

  it('says nothing about a session for a key or a browser nobody signed into, even running', () => {
    const html = renderEditable([capability({ id: 1 })], { canEdit: false, running: true });
    expect(html).not.toContain('A session will work out');
  });
});

describe('Capabilities, the stale Specification table note', () => {
  it('shows the note and names the column given, with a heading in the Specification', () => {
    const html = renderEditable([capability({ id: 1 })], {
      specification: '## Capabilities\n\n| a | b |\n',
      shapingColumn: 'Zarnathor',
    });
    expect(html).toContain('Passes judge the capabilities listed in this section, not the table in the Specification.');
    expect(html).toContain('Or move this ambition back to Zarnathor.');
  });

  it('names only the first way with no shaping column', () => {
    const html = renderEditable([capability({ id: 1 })], {
      specification: '## Capabilities\n',
      shapingColumn: null,
    });
    expect(html).toContain('To clear it, delete the table from the Specification.');
    expect(html).not.toContain('Or move this ambition back to');
  });

  it('shows no note with no heading in the Specification', () => {
    const html = renderEditable([capability({ id: 1 })], {
      specification: 'no heading here, just prose',
      shapingColumn: 'Zarnathor',
    });
    expect(html).not.toContain('Passes judge the capabilities listed in this section');
  });

  it('shows no note with no Specification given', () => {
    const html = renderEditable([capability({ id: 1 })], { specification: null, shapingColumn: 'Zarnathor' });
    expect(html).not.toContain('Passes judge the capabilities listed in this section');
  });
});

describe('CapabilityEditForm', () => {
  const renderForm = (over: Partial<Capability>): string[] =>
    renderToStaticMarkup(
      <CapabilityEditForm issueKey="AER-1" capability={capability(over)} onSaved={async () => {}} onCancel={() => {}} />,
    ).match(/<input[^>]*>/g) ?? [];

  it('holds the written name, first, held to 60 characters and named for its capability', () => {
    const inputs = renderForm({ statement: 'alpha', name: 'Ordering', shortName: 'Ordering' });

    expect(inputs).toHaveLength(3);
    expect(inputs[0]).toContain('aria-label="Name, up to 60 characters: alpha"');
    expect(inputs[0]).toContain('maxLength="60"');
    expect(inputs[0]).toContain('value="Ordering"');
    expect(inputs[1]).toContain('aria-label="Statement: alpha"');
  });

  it('is empty with no written name, even with a short name standing in', () => {
    const inputs = renderForm({ statement: 'alpha', name: null, shortName: 'stand-in' });

    expect(inputs[0]).toContain('value=""');
    expect(inputs[0]).not.toContain('stand-in');
  });
});

describe('Serves', () => {
  it('returns null off an epic', () => {
    expect(renderServes([{ ambitionKey: 'AER-1', capabilityId: 1, position: 1, statement: 'a', state: 'holds', projectKey: 'AER' }], ambition)).toBe('');
  });

  it('returns null when it serves nothing', () => {
    expect(renderServes([])).toBe('');
    expect(renderServes(null)).toBe('');
  });

  it('draws the ambition key, position, statement and state per row, in array order', () => {
    const html = renderServes([
      { ambitionKey: 'AER-1', capabilityId: 1, position: 2, statement: 'zeta', state: 'holds', projectKey: 'AER' },
      { ambitionKey: 'AER-1', capabilityId: 2, position: 1, statement: 'alpha', state: 'not_checked', projectKey: 'AER' },
    ]);
    expect(html).toContain('href="/issues/AER-1"');
    expect(html).toContain('#2');
    expect(html).toContain('#1');
    expect(html).toContain('Holds');
    expect(html).toContain('Not checked');
    expect(html.indexOf('zeta')).toBeLessThan(html.indexOf('alpha'));
  });

  it('draws a loose capability with its project key as plain text and no position', () => {
    const html = renderServes([
      { ambitionKey: null, capabilityId: 7, position: null, statement: 'loose one', state: 'holds', projectKey: 'AER' },
    ]);
    expect(html).toContain('AER');
    expect(html).toContain('loose one');
    expect(html).not.toContain('/issues/null');
    expect(html).not.toContain('href="/issues/AER"');
    expect(html).not.toMatch(/#\d/);
  });
});

describe('Serves, edited by a person', () => {
  const servable: ServableCapabilities = {
    ambitionKey: 'AER-1',
    capabilities: [
      capability({ id: 1, position: 1, statement: 'alpha', state: 'holds' }),
      capability({ id: 2, position: 2, statement: 'beta', state: 'not_checked' }),
      capability({ id: 3, position: 3, statement: 'gamma', state: 'cannot_tell' }),
    ],
    loose: [],
  };
  const person = { canEdit: true, servable, onSave: async () => true };
  const checkboxes = (html: string) => html.match(/<input[^>]*type="checkbox"[^>]*>/g) ?? [];

  it('draws every capability of the ambition for an epic that serves nothing, none ticked', () => {
    const html = renderServes([], epic, person);

    expect(checkboxes(html)).toHaveLength(3);
    expect(html).not.toContain('checked=""');
    expect(html).toContain('alpha');
    expect(html).toContain('gamma');
    expect(html).toContain('#2');
    expect(html).toContain('Holds');
    expect(html).toContain('Not checked');
  });

  it('ticks only the capabilities the epic serves', () => {
    const html = renderServes(
      [{ ambitionKey: 'AER-1', capabilityId: 2, position: 2, statement: 'beta', state: 'not_checked', projectKey: 'AER' }],
      epic,
      person,
    );

    const boxes = checkboxes(html);
    expect(boxes).toHaveLength(3);
    expect(boxes.filter((b) => b.includes('checked=""'))).toHaveLength(1);
    expect(boxes[1]).toContain('checked=""');
  });

  it('names each tick box by its statement, inside one label', () => {
    const html = renderServes([], epic, person);

    const label = html.slice(html.indexOf('<label'), html.indexOf('</label>'));
    expect(label).toContain('type="checkbox"');
    expect(label).toContain('>#1<');
    expect(label).toContain('>alpha<');
  });

  it('draws Save disabled while nothing has changed', () => {
    const html = renderServes([], epic, person);

    const save = html.slice(html.lastIndexOf('<button'), html.indexOf('Save'));
    expect(save).toContain('disabled');
  });

  it('shows a refusal as its own sentence', () => {
    const html = renderServes([], epic, { ...person, writeError: 'capability 9 belongs to another ambition' });

    expect(html).toContain('capability 9 belongs to another ambition');
  });

  it('says so for an ambition with no capabilities', () => {
    const html = renderServes([], epic, { ...person, servable: { ambitionKey: 'AER-1', capabilities: [], loose: [] } });

    expect(html).toContain('no capabilities');
  });

  it('draws nothing for an epic that serves nothing when the reader is not a person', () => {
    expect(renderServes([], epic, { canEdit: false, servable })).toBe('');
  });

  it('reads the list, without tick boxes or Save, when the reader is not a person', () => {
    const html = renderServes(
      [{ ambitionKey: 'AER-1', capabilityId: 2, position: 2, statement: 'beta', state: 'not_checked', projectKey: 'AER' }],
      epic,
      { canEdit: false, servable },
    );

    expect(html).toContain('beta');
    expect(html).not.toContain('type="checkbox"');
    expect(html).not.toContain('Save');
  });

  it('draws nothing for an epic beneath no ambition that serves nothing', () => {
    expect(renderServes([], epic, { canEdit: true, servable: null })).toBe('');
  });

  it('draws nothing on an ambition', () => {
    expect(renderServes([], ambition, person)).toBe('');
  });

  describe('with loose capabilities', () => {
    const looseCapability = (over: Partial<LooseCapability>): LooseCapability => ({
      ...capability({}),
      position: null,
      projectId: 1,
      ambitionKey: null,
      ...over,
    });
    const loose = [
      looseCapability({ id: 11, statement: 'upload works', state: 'holds' }),
      looseCapability({ id: 12, statement: 'search is fast', state: 'not_checked' }),
    ];
    const heading = 'Project capabilities no ambition drives.';

    it('draws the loose list alone, under its heading, for an epic beneath no ambition', () => {
      const html = renderServes([], epic, { ...person, servable: { ambitionKey: null, capabilities: [], loose } });

      expect(checkboxes(html)).toHaveLength(2);
      expect(html).toContain(heading);
      expect(html).toContain('upload works');
      expect(html).toContain('search is fast');
      expect(html).toContain('Holds');
      expect(html).not.toContain('capabilities of');
      expect(html).not.toContain('no capabilities');
      expect(html).not.toMatch(/#\d/);
    });

    it('draws the ambition\'s list first and the loose list after it', () => {
      const html = renderServes([], epic, { ...person, servable: { ...servable, loose } });

      expect(checkboxes(html)).toHaveLength(5);
      expect(html).toContain('capabilities of');
      expect(html.indexOf('gamma')).toBeLessThan(html.indexOf(heading));
      expect(html.indexOf(heading)).toBeLessThan(html.indexOf('upload works'));
      expect(html.match(/<ul/g)).toHaveLength(2);
    });

    it('keeps the empty note for an ambition with no capabilities, and the loose list', () => {
      const html = renderServes([], epic, {
        ...person,
        servable: { ambitionKey: 'AER-1', capabilities: [], loose },
      });

      expect(html).toContain('no capabilities');
      expect(html).toContain(heading);
      expect(checkboxes(html)).toHaveLength(2);
    });

    it('draws a served loose capability ticked', () => {
      const html = renderServes(
        [{ ambitionKey: null, capabilityId: 12, position: null, statement: 'search is fast', state: 'not_checked', projectKey: 'AER' }],
        epic,
        { ...person, servable: { ambitionKey: null, capabilities: [], loose } },
      );

      const boxes = checkboxes(html);
      expect(boxes).toHaveLength(2);
      expect(boxes[0]).not.toContain('checked=""');
      expect(boxes[1]).toContain('checked=""');
    });

    it('draws no loose heading when the project has none', () => {
      expect(renderServes([], epic, person)).not.toContain(heading);
    });

    it('draws nothing for a person when the epic has no ambition and serves nothing', () => {
      expect(renderServes([], epic, { canEdit: true, servable: null })).toBe('');
    });

    it('reads a served loose capability as its project key and statement, for anybody else', () => {
      const html = renderServes(
        [{ ambitionKey: null, capabilityId: 12, position: null, statement: 'search is fast', state: 'not_checked', projectKey: 'AER' }],
        epic,
        { canEdit: false, servable: { ambitionKey: null, capabilities: [], loose } },
      );

      expect(html).toContain('AER');
      expect(html).toContain('search is fast');
      expect(html).not.toContain('type="checkbox"');
      expect(html).not.toContain('<a ');
      expect(html).not.toMatch(/#\d/);
    });
  });
});

describe('DatedAt', () => {
  it('prints the date inline and puts the full time and the ago phrase in the title', () => {
    const at = '2026-01-01T00:00:00Z';
    const html = renderToStaticMarkup(<DatedAt at={at} now={new Date('2026-01-03T00:00:00Z')} />);
    expect(html).toContain(`dateTime="${at}"`);
    expect(html).toContain(`>${new Date(at).toLocaleDateString()}</time>`);
    expect(html).toContain(new Date(at).toLocaleString());
    expect(html).toContain('2 days ago');
  });
});

describe('EpicsInFlight', () => {
  const columns = [
    { id: 1, name: 'In Progress', isTerminal: false, isDeferred: false, color: '#3366cc' },
    { id: 2, name: 'In Review', isTerminal: false, isDeferred: false, color: '#3366cc' },
    { id: 3, name: 'Done', isTerminal: true, isDeferred: false, color: '#3366cc' },
    { id: 4, name: 'Parked', isTerminal: false, isDeferred: true, color: '#3366cc' },
  ] as Status[];

  const child = (key: string, statusId: number): ChildRollup =>
    ({ issue: { key, type: 'epic', title: `title ${key}`, statusId }, isLeaf: false }) as ChildRollup;

  const rollupOf = (...children: ChildRollup[]): IssueRollup => ({ key: 'AER-1', children }) as IssueRollup;

  const renderEpics = (
    issue: Issue,
    rollup: IssueRollup | null,
    capabilities: Capability[] | null = [],
    error: string | null = null,
  ): string =>
    renderToStaticMarkup(
      <MemoryRouter>
        <EpicsInFlight issue={issue} rollup={rollup} error={error} capabilities={capabilities} statuses={columns} />
      </MemoryRouter>,
    );

  const caps = [
    capability({ id: 1, position: 1, statement: 'first', servedBy: ['AER-10'] }),
    capability({ id: 2, position: 2, statement: 'second', servedBy: ['AER-10', 'AER-11'] }),
  ];

  it('lists the open epics with their column and served capabilities, and leaves a closed one out', () => {
    const html = renderEpics(
      { ...ambition, wipLimit: null } as Issue,
      rollupOf(child('AER-10', 1), child('AER-11', 2), child('AER-12', 3)),
      caps,
    );
    expect(html).toContain('href="/issues/AER-10"');
    expect(html).toContain('href="/issues/AER-11"');
    expect(html).toContain('In Progress');
    expect(html).toContain('In Review');
    expect(html).toContain('#1');
    expect(html).toContain('#2');
    expect(html).toContain('2 open, runs 1 at once');
    expect(html).not.toContain('AER-12');
  });

  it('reads the ambition\'s own limit', () => {
    const html = renderEpics(
      { ...ambition, wipLimit: 2 } as Issue,
      rollupOf(child('AER-10', 1), child('AER-11', 2)),
      caps,
    );
    expect(html).toContain('2 open, runs 2 at once');
  });

  it('says so, and draws no list, with no open epic', () => {
    const html = renderEpics(ambition, rollupOf(child('AER-10', 3), child('AER-11', 4)), caps);
    expect(html).toContain('No epic is open under this ambition.');
    expect(html).not.toContain('<ul');
    expect(html).not.toContain('runs');
  });

  it.each([
    ['an epic', 'epic'],
    ['a story', 'story'],
    ['a task', 'task'],
  ])('draws nothing on %s', (_, type) => {
    expect(renderEpics({ key: 'AER-3', type } as Issue, rollupOf(child('AER-10', 1)), caps)).toBe('');
  });
});
