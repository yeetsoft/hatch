import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { PitchAgentsLine, PitchCards, PitchVerdicts } from './PitchCard';
import { PitchOrderSwitch, PitchSourceSwitch } from './PitchSwitches';
import { renderMarkdown } from '../lib/markdown';
import { PitchCalls } from './PitchCalls';
import { PitchDecidedRow } from './PitchDecidedList';
import { pitchEmptyWords } from '../lib/pitches';
import type { Choice } from '../lib/pitches';
import type { Pitch, PitchOrder, PitchSourceCount } from '../types';

/* No DOM here, so this is structural - react-dom/server, as BallotCards.test.tsx
   reads. What a press does is in lib/pitches.test.ts, where it can be called. */

vi.mock('../lib/markdown', () => ({ renderMarkdown: vi.fn((source: string) => `<p>${source}</p>`) }));
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const noop = () => undefined;

const pitch = (id: number, over: Partial<Pitch> = {}): Pitch => ({
  id,
  projectId: 1,
  projectKey: 'PRJ',
  title: `Pitch ${id}`,
  body: `Body of ${id}`,
  sourceKind: 'person',
  source: 'Sam',
  filedBy: 'Sam',
  filedByKey: false,
  state: 'waiting',
  asked: 1,
  issueKey: null,
  createdAt: '2026-12-01T00:00:00Z',
  updatedAt: '2026-12-01T00:00:00Z',
  verdicts: null,
  canFile: null,
  agents: null,
  ...over,
});

const own: Choice = { kind: 'own' };

const cards = (pitches: Pitch[], choice: Choice = own, order: PitchOrder = 'oldest') =>
  renderToStaticMarkup(
    <MemoryRouter>
      <PitchCards pitches={pitches} choice={choice} order={order} onDecided={noop} onList={noop} />
    </MemoryRouter>,
  );

describe('PitchCards', () => {
  it('shows the oldest waiting pitch, with its project, its body and where it is in the queue', () => {
    const html = cards([pitch(1), pitch(2), pitch(3)]);

    expect(html).toContain('Pitch 1');
    expect(html).not.toContain('Pitch 2');
    expect(html).toContain('Body of 1');
    expect(html).toContain('PRJ');
    expect(html).toContain('1 of 3, oldest first');
  });

  it('draws the three calls and a Skip that has somewhere to go', () => {
    const html = cards([pitch(1), pitch(2)]);

    expect(html).toContain('>Yes<');
    expect(html).toContain('>Yes, with design<');
    expect(html).toContain('>No<');
    expect(html).toMatch(/<button(?![^>]*disabled)[^>]*>Skip<\/button>/);
  });

  it('disables Skip where there is only the one card', () => {
    expect(cards([pitch(1)])).toMatch(/<button[^>]*disabled[^>]*>Skip<\/button>/);
  });

  it('links a brainstorm\'s key to that ticket', () => {
    const html = cards([pitch(1, { sourceKind: 'brainstorm', source: 'PRJ-9' })]);
    expect(html).toMatch(/<a href="\/issues\/PRJ-9"[^>]*>PRJ-9<\/a>/);
  });

  it('names a person or a key as the source, and says which', () => {
    expect(cards([pitch(1, { source: 'Sam' })])).toContain('from Sam');
    expect(cards([pitch(1, { sourceKind: 'key', source: 'ci', filedByKey: true })])).toContain('from ci (key)');
  });

  it('ends the position line with the order the queue came in', () => {
    expect(cards([pitch(1)], own, 'agents')).toContain('1 of 1, agents&#x27; pick');
    expect(cards([pitch(1)], own, 'asked')).toContain('1 of 1, most asked for');
  });

  it('counts the pitches every agent said no to at the end of the position line', () => {
    const no = { yes: 0, yesDesign: 0, no: 1 };
    const html = cards([pitch(1), pitch(2, { agents: no }), pitch(3, { agents: no })], own, 'agents');
    expect(html).toContain('1 of 3, agents&#x27; pick, 2 the agents said no to');
  });

  it('ends the position line at the order where no agent said no to a pitch', () => {
    const html = cards([pitch(1), pitch(2, { agents: { yes: 1, yesDesign: 0, no: 1 } })], own, 'agents');
    expect(html).toContain('1 of 2, agents&#x27; pick<');
    expect(html).not.toContain('said no to');
  });

  it('says whose queue is empty where it is an outside source', () => {
    expect(cards([], { kind: 'outside', source: 'sentinel' })).toContain('No pitch from sentinel is waiting');
  });

  it('says no pitch is waiting, and points to the decided list', () => {
    const html = cards([]);
    expect(html).toContain(pitchEmptyWords());
    expect(html).toContain('Show the decided list');
  });
});

const calls = (canFile: boolean | null, hasLadder = false) =>
  renderToStaticMarkup(<PitchCalls pitchId={1} canFile={canFile} hasLadder={hasLadder} onDone={noop} />);

describe('PitchCalls', () => {
  it('draws a reason box two lines high and capped at the server\'s 500', () => {
    const html = calls(true);
    expect(html).toContain('<textarea');
    expect(html).toContain('rows="2"');
    expect(html).toContain('maxLength="500"');
  });

  it('holds the calls until the pitch has said whether the caller may file it', () => {
    const html = calls(null);
    expect(html.match(/disabled=""/g)?.length).toBe(3);
  });

  it('says a yes files, where the caller may file', () => {
    const html = calls(true);
    expect(html).toContain('Yes files this as an epic');
    expect(html).not.toContain('disabled=""');
  });

  it('says a yes makes an area, where the project has a ladder', () => {
    const html = calls(true, true);
    expect(html).toContain('Yes makes this an area on Portfolio');
    expect(html).not.toContain('epic');
  });

  it('says a yes will not file, where the caller may not', () => {
    const html = calls(false);
    expect(html).toContain('Your yes will not file this');
    expect(html).toContain('an owner or approver files it');
  });
});

const row = (p: Pitch) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <PitchDecidedRow pitch={p} onDecided={noop} />
    </MemoryRouter>,
  );

describe('PitchDecidedRow', () => {
  it('links a filed pitch to its epic and offers no calls', () => {
    const html = row(pitch(1, { state: 'filed', issueKey: 'PRJ-12' }));
    expect(html).toMatch(/<a href="\/issues\/PRJ-12"[^>]*>PRJ-12<\/a>/);
    expect(html).not.toContain('<textarea');
  });

  it('links a pitch filed as an area to it on Portfolio', () => {
    const html = row(pitch(1, { state: 'filed', issueKey: null, area: { id: 4, name: 'Alerts' } }));
    expect(html).toMatch(/Filed as area <a href="\/portfolio\?area=4"[^>]*>Alerts<\/a>/);
    expect(html).not.toContain('/issues/');
  });

  it('shows a turned-down pitch\'s reason, and keeps its three calls', () => {
    const html = row(
      pitch(2, {
        state: 'turned_down',
        canFile: true,
        verdicts: [{ id: 1, actor: 'Sam', byKey: false, call: 'no', reason: 'Too big for now', at: '2026-12-02T00:00:00Z', sameAsKey: null }],
      }),
    );
    // Before its own read lands the row has no verdicts, so the reason is the read's. The calls are there regardless.
    expect(html).toContain('>Yes<');
    expect(html).toContain('>Yes, with design<');
    expect(html).toContain('>No<');
    expect(html).toContain('Turned down');
  });
});

describe('an outside pitch', () => {
  const hostile = '**bold** [a](http://x) ![i](http://y/z.png)';
  const outside = (over: Partial<Pitch> = {}) =>
    pitch(1, { sourceKind: 'outside', source: 'sentinel', body: hostile, ...over });

  it('shows its characters as they came, with no link and no image', () => {
    const html = cards([outside()], { kind: 'outside', source: 'sentinel' });

    expect(html).toContain('**bold** [a](http://x) ![i](http://y/z.png)');
    expect(html).not.toContain('<a ');
    expect(html).not.toContain('<img');
    expect(html).toContain('hatch-pitch-plain');
  });

  it('never gives its text to the Markdown renderer, though a brainstorm\'s still goes', () => {
    vi.mocked(renderMarkdown).mockClear();
    cards([outside()]);
    expect(renderMarkdown).not.toHaveBeenCalled();

    cards([pitch(2, { sourceKind: 'brainstorm', source: 'PRJ-9' })]);
    expect(renderMarkdown).toHaveBeenCalledTimes(1);
  });

  it('names its source, and says it was sent from outside and shown as sent', () => {
    const html = cards([outside()]);
    expect(html).toContain('sentinel');
    expect(html).toContain('Sent from outside');
    expect(html).toContain('as sent');
  });

  it('says how often it was asked for only above one', () => {
    expect(cards([outside({ asked: 14 })])).toContain('asked for 14 times');
    expect(cards([outside({ asked: 1 })])).not.toContain('asked for');
  });

  it('is drawn as plain text on its own page too, where a person was handed its link', () => {
    // OnePitch hands the same card the same pitch.
    const html = cards([outside({ body: '<script>x</script> **b**' })]);
    expect(html).not.toContain('<script>');
    expect(html).toContain('&lt;script&gt;x&lt;/script&gt; **b**');
  });
});

describe('PitchAgentsLine', () => {
  const line = (agents: Parameters<typeof PitchAgentsLine>[0]['agents'], open = true) =>
    renderToStaticMarkup(<PitchAgentsLine agents={agents} open={open} onToggle={noop} />);

  it('reads what the agents said, as a button that says whether it is open', () => {
    const html = line({ yes: 2, yesDesign: 0, no: 1 });
    expect(html).toContain('Agents: 2 yes, 1 no');
    expect(html).toContain('aria-expanded="true"');
    expect(line({ yes: 2, yesDesign: 0, no: 1 }, false)).toContain('aria-expanded="false"');
  });

  it('draws nothing where no agent has called', () => {
    expect(line({ yes: 0, yesDesign: 0, no: 0 })).toBe('');
    expect(line(null)).toBe('');
  });

  it('is open on the card, with the verdicts under it', () => {
    const html = cards([pitch(1, { agents: { yes: 1, yesDesign: 0, no: 0 } })]);
    expect(html).toContain('Agents: 1 yes');
    expect(html).toContain('aria-expanded="true"');
  });
});

describe('PitchVerdicts', () => {
  it('links the issue a call says the pitch repeats', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <PitchVerdicts
          verdicts={[{ id: 1, actor: 'ci', byKey: true, call: 'no', reason: 'a repeat', at: '2026-12-02T00:00:00Z', sameAsKey: 'PRJ-7' }]}
        />
      </MemoryRouter>,
    );
    expect(html).toMatch(/<a href="\/issues\/PRJ-7"[^>]*>PRJ-7<\/a>/);
  });
});

describe('the decided row\'s agents line', () => {
  const agents = { yes: 2, yesDesign: 0, no: 1 };

  it('starts closed on a filed row, with no verdicts shown', () => {
    const html = row(pitch(1, { state: 'filed', issueKey: 'PRJ-1', agents }));
    expect(html).toContain('Agents: 2 yes, 1 no');
    expect(html).toContain('aria-expanded="false"');
  });

  it('starts open on a turned-down row, whose verdicts it reads already', () => {
    expect(row(pitch(1, { state: 'turned_down', canFile: true, agents }))).toContain('aria-expanded="true"');
  });

  it('says how often the idea was asked for', () => {
    expect(row(pitch(1, { state: 'filed', issueKey: 'PRJ-1', asked: 3 }))).toContain('asked for 3 times');
    expect(row(pitch(1, { state: 'filed', issueKey: 'PRJ-1', asked: 1 }))).not.toContain('asked for');
  });
});

describe('the switches', () => {
  const counts: PitchSourceCount[] = [
    { sourceKind: 'outside', source: 'sentinel', count: 4 },
    { sourceKind: 'person', source: null, count: 2 },
  ];

  it('offers own, then each outside source, each with its count, and presses the chosen', () => {
    const html = renderToStaticMarkup(<PitchSourceSwitch sources={counts} choice={own} onPick={noop} />);
    expect(html).toMatch(/aria-pressed="true"[^>]*>Own pitches <span[^>]*>2<\/span>/);
    expect(html).toMatch(/aria-pressed="false"[^>]*>From sentinel <span[^>]*>4<\/span>/);
  });

  it('keeps an emptied choice on the switch with a count of 0', () => {
    const html = renderToStaticMarkup(
      <PitchSourceSwitch sources={[counts[0]]} choice={own} onPick={noop} />,
    );
    expect(html).toMatch(/aria-pressed="true"[^>]*>Own pitches <span[^>]*>0<\/span>/);
  });

  it('is not drawn where there is nothing to choose between', () => {
    const html = renderToStaticMarkup(<PitchSourceSwitch sources={[counts[1]]} choice={own} onPick={noop} />);
    expect(html).toBe('');
  });

  it('offers the three orders, with the chosen pressed', () => {
    const html = renderToStaticMarkup(<PitchOrderSwitch order="agents" onPick={noop} />);
    expect(html).toContain('>Oldest first<');
    expect(html).toMatch(/aria-pressed="true"[^>]*>Agents&#x27; pick</);
    expect(html).toContain('>Most asked for<');
  });

  it('names no button the page presses by name', () => {
    const html =
      renderToStaticMarkup(<PitchSourceSwitch sources={counts} choice={own} onPick={noop} />) +
      renderToStaticMarkup(<PitchOrderSwitch order="oldest" onPick={noop} />);
    for (const taken of ['Decided', 'One at a time', 'Yes', 'No', 'Skip'])
      expect(html).not.toContain(`>${taken}<`);
  });
});

describe('PitchLinks', () => {
  const drawn = { id: 7, title: 'Drawn', source: 'Sam', state: 'filed', issueKey: 'PRJ-9' } as const;

  it('names the pitch that drew on a seed, as a link to it and to its epic', () => {
    const html = cards([pitch(1, { drawnOnBy: [drawn] })]);
    expect(html).toContain('Drawn on by');
    expect(html).toContain('href="/portfolio?filter=has-proposal&amp;pitch=7"');
    expect(html).toContain('href="/issues/PRJ-9"');
  });

  it('leaves out the epic link where none is filed', () => {
    const html = cards([pitch(1, { drawnOnBy: [{ ...drawn, issueKey: null }] })]);
    expect(html).toContain('href="/portfolio?filter=has-proposal&amp;pitch=7"');
    expect(html).not.toContain('href="/issues/');
  });

  it('lists each seed a pitch drew on, as a link', () => {
    const html = cards([
      pitch(1, {
        drewOn: [
          { id: 4, title: 'Seed four', source: 'ci', state: 'waiting', issueKey: null },
          { id: 5, title: 'Seed five', source: 'ci', state: 'waiting', issueKey: null },
        ],
      }),
    ]);
    expect(html).toContain('Drew on');
    expect(html).not.toContain('Drawn on by');
    expect(html).toContain('href="/portfolio?filter=has-proposal&amp;pitch=4"');
    expect(html).toContain('href="/portfolio?filter=has-proposal&amp;pitch=5"');
  });

  it.each([
    ['neither', {}],
    ['both empty', { drewOn: [], drawnOnBy: [] }],
    ['both null', { drewOn: null, drawnOnBy: null }],
  ])('shows nothing extra for a pitch with %s', (_name, over) => {
    const html = cards([pitch(1, over)]);
    expect(html).not.toContain('Drew on');
    expect(html).not.toContain('Drawn on by');
  });

  it('escapes a title that is markup', () => {
    const html = cards([pitch(1, { drawnOnBy: [{ ...drawn, title: '<b>x</b>' }] })]);
    expect(html).toContain('&lt;b&gt;');
    expect(html).not.toContain('<b>x</b>');
  });

  it('shows the same links on the decided list\'s row', () => {
    const html = row(
      pitch(1, {
        state: 'filed',
        issueKey: 'PRJ-2',
        drewOn: [{ id: 4, title: 'Seed four', source: 'ci', state: 'waiting', issueKey: null }],
        drawnOnBy: [drawn],
      }),
    );
    expect(html).toContain('Drew on');
    expect(html).toContain('Drawn on by');
    expect(html).toContain('href="/portfolio?filter=has-proposal&amp;pitch=4"');
    expect(html).toContain('href="/portfolio?filter=has-proposal&amp;pitch=7"');
    expect(html).toContain('href="/issues/PRJ-9"');
  });
});
