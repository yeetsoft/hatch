import { describe, expect, it } from 'vitest';
import type { ReadinessRead } from '../../../types';
import { lookOf } from '../../../lib/readiness';
import { sentenceText } from '../../../lib/readinessSentence';
import { blankState, readFrom } from './smallState';

const state = () => ({ ...blankState(), project: { ...blankState().project, id: 1, key: 'CAFE', name: 'Comet Café' } });

describe('GET /api/readiness', () => {
  it('answers the scale, its four stages and the sample project\'s areas', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    expect(body.levels.map((l) => l.level)).toEqual([0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
    expect(body.stages.map((s) => s.name)).toEqual(['Concept', 'Prototype', 'Beta', 'Live']);
    expect(body.projects.map((p) => p.key)).toEqual(['CAFE']);
    expect(body.projects[0].areas.length).toBeGreaterThanOrEqual(8);
  });

  it('draws all five looks, one area under another and one heading', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const areas = body.projects[0].areas;
    const looks = new Set(areas.flatMap((a) => a.capabilities.map(lookOf)));
    expect([...looks].sort()).toEqual(['delivered', 'in-progress', 'not-started', 'stopped', 'waiting']);
    expect(areas.some((a) => a.parentId !== null)).toBe(true);
    expect(areas.filter((a) => a.level === null)).toHaveLength(1);
  });

  it('reads each sentence as the design writes it', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness');
    const sentence = (name: string) => sentenceText(body.projects[0].areas.find((a) => a.name === name)!);
    expect(sentence('Ordering')).toBe(
      'To TRL 6: Orders hold up at a full lunch rush is being built; Allergens show on each drink does not hold yet.',
    );
    expect(sentence('Menus')).toMatch(/^To TRL 7: The seasonal swap runs on its own stopped holding on \d+ \w+\.$/);
    expect(sentence('Paying with a credit')).toBe(
      'To TRL 5: A real credit is taken off waits on a person; A refund returns the credit could not be told.',
    );
    expect(sentence('Accessibility')).toBe('Nothing is left to prove.');
    expect(sentence('Loyalty stamps')).toBe('Nothing is written yet.');
    expect(sentence('Station operations')).toBeNull();
  });

  it('answers no areas for a project the sample does not hold', async () => {
    const { body } = await readFrom<ReadinessRead>(state(), '/api/readiness?projectId=99');
    expect(body.projects).toEqual([]);
  });
});
