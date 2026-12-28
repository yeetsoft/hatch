import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ReadinessPaceSettings } from './ReadinessPaceDialog';
import { UNTOUCHED } from '../lib/readinessPace';
import type { Project, ReadinessProject } from '../types';

const ladder = { version: 1, stages: [], levels: [] };

const readiness = (over: Partial<ReadinessProject> = {}): ReadinessProject => ({
  id: 1,
  key: 'AER',
  name: 'Aerial',
  areas: [],
  ladder,
  shaping: { dailyLimit: 5, filedInDay: 4, waiting: 2, nextMayFileAt: null },
  allowance: { perDay: 0, startedInDay: 0, holdsNothing: false },
  proposals: [],
  ...over,
});

const held = (over: Partial<Project> = {}) => ({ id: 1, canAdminister: true, ...over }) as Project;

const render = (props: Partial<Parameters<typeof ReadinessPaceSettings>[0]> = {}) => {
  const project = props.project ?? readiness();
  return renderToStaticMarkup(
    <ReadinessPaceSettings
      projects={[project]}
      project={project}
      saved={held()}
      typed={UNTOUCHED}
      errors={{}}
      busy={false}
      onProject={() => {}}
      onType={() => {}}
      {...props}
    />,
  );
};

describe('ReadinessPaceSettings', () => {
  it('gives an owner a box for each setting, on what is held', () => {
    const html = render({ saved: held({ areasClimbingAtOnce: 7, agentAllowancePerDay: 8, shapingDailyLimit: 12 }) });

    expect(html).toMatch(/Areas climbing at once<\/span><input[^>]*type="number"[^>]*min="1"[^>]*max="100"[^>]*value="7"/);
    expect(html).toMatch(/Pitches an agent may start a day<\/span><input[^>]*min="0"[^>]*max="100"[^>]*value="8"/);
    expect(html).toMatch(/Shaping tickets filed a day<\/span><input[^>]*min="1"[^>]*max="100"[^>]*value="12"/);
    expect(html).toContain('A start is on the owner&#x27;s authority.');
    expect(html).toContain('4 filed in the last 24 hours, 2 asks waiting.');
    expect(html).toContain('0 climbing now, 0 waiting for a place.');
    expect(html).toContain('0 started in the last 24 hours, 0 pitches waiting.');
  });

  it('gives anyone else sentences and no box', () => {
    const html = render({ saved: held({ canAdminister: false }) });

    expect(html).not.toContain('<input');
    expect(html).toContain('Up to 3 areas climb at once.');
    expect(html).toContain('Agents only advise');
    expect(html).toContain('Hatch files up to 5 shaping tickets a day.');
    expect(html).not.toContain('owner&#x27;s authority');
  });

  it('says what needs a ladder where there is none, and counts neither', () => {
    const html = render({ project: readiness({ ladder: null, allowance: null, proposals: null }) });

    expect(html).toContain('Climbs need a ladder.');
    expect(html).toContain('It acts only in a project with a ladder.');
    expect(html).not.toContain('climbing now');
    expect(html).not.toContain('pitches waiting');
  });

  it('shows a refusal beside its own box, and keeps what was typed', () => {
    const html = render({ typed: { ...UNTOUCHED, climbs: '101' }, errors: { climbs: 'areas climbing at once is 1 to 100' } });

    expect(html).toContain('value="101"');
    expect(html).toContain('<span class="hatch-field__error" role="alert">areas climbing at once is 1 to 100</span>');
    expect(html.indexOf('areas climbing at once is 1 to 100')).toBeLessThan(html.indexOf('Pitches an agent may start a day'));
  });

  it('opens the allowance box blank where it holds nothing, the old number greyed', () => {
    const html = render({ saved: held({ agentAllowancePerDay: 8, agentAllowanceHoldsNothing: true }) });

    expect(html).toMatch(/Pitches an agent may start a day<\/span><input[^>]*placeholder="8"[^>]*value=""/);
    expect(html).toContain('The allowance holds nothing until an owner sets it again.');
  });

  it('offers Project only where there is more than one', () => {
    expect(render()).not.toContain('Project to pace');
    expect(render({ projects: [readiness(), readiness({ id: 2, key: 'BAY', name: 'Bayside' })] })).toContain('Project to pace');
  });

  it('draws no setting before the project has been read', () => {
    const html = render({ saved: null });

    expect(html).toContain('Loading');
    expect(html).not.toContain('Areas climbing at once');
  });
});
