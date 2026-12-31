import { describe, expect, it } from 'vitest';
import type { Attention, Utilization } from '../../../types';
import { ago, ahead, resolveSample } from '../../sample';
import { runners as sampleRunners } from '../../sample/runners';
import { blankState, COLUMN, issuesOf, MINUTE, NOW, questionOf, readFrom, HOUR } from './smallState';

const runners = resolveSample(sampleRunners, NOW);

const attentionState = {
  ...blankState(),
  issues: issuesOf([
    { key: 'R-1', type: 'task', title: 'In review with a pull request', statusId: COLUMN.review, pullRequestUrl: 'https://forge.example.com/x/pull/1' },
    { key: 'R-2', type: 'task', title: 'In review with nowhere to look', statusId: COLUMN.review },
    { key: 'R-3', type: 'task', title: 'Still being built', statusId: COLUMN.doing, pullRequestUrl: 'https://forge.example.com/x/pull/2' },
  ]),
  questions: [questionOf(1, 'R-3', 1 * HOUR), questionOf(2, 'R-1', 5 * HOUR, 'build')],
  // Quark has gone quiet, so being out of usage does not count for it.
  runners: runners.map((runner) => (runner.name === 'Quark' ? { ...runner, exhaustedUntil: resolveSample(ahead('1h'), NOW) } : runner)),
};

describe('GET /api/attention', () => {
  it('reviews the cards in the column before the first terminal one that carry a pull request', async () => {
    const { body } = await readFrom<Attention>(attentionState, '/api/attention');
    expect(body.reviews.map((review) => review.key)).toEqual(['R-1']);
    expect(body.reviews[0]).toMatchObject({ buildState: 'unknown', holdsTrunk: null, trunk: null });
    expect(body.inReviewWithoutPullRequest).toBe(1);
  });

  it('lists every open question, oldest first, and invents no conflict or build', async () => {
    const { body } = await readFrom<Attention>(attentionState, '/api/attention');
    expect(body.questions.map((question) => question.id)).toEqual([2, 1]);
    expect([body.conflicts, body.failingBuilds, body.trunkBuilds, body.reviewsHeldBack]).toEqual([[], [], [], 0]);
  });

  it('leaves out a parked card and its question, by its own pause or its project’s', async () => {
    const own = { ...attentionState, issues: attentionState.issues.map((issue) => (issue.key === 'R-1' ? { ...issue, priorityOwn: 'paused' as const } : issue)) };
    const { body } = await readFrom<Attention>(own, '/api/attention');
    expect([body.reviews.length, body.inReviewWithoutPullRequest, body.questions.map((question) => question.id)]).toEqual([0, 1, [1]]);

    const project = { ...attentionState, project: { ...attentionState.project, priority: 'paused' as const, priorityAt: null } };
    const { body: all } = await readFrom<Attention>(project, '/api/attention');
    expect([all.reviews.length, all.inReviewWithoutPullRequest, all.questions.length]).toEqual([0, 0, 0]);
  });

  it('keeps the question on a paused issue in a done column', async () => {
    const done = {
      ...attentionState,
      issues: attentionState.issues.map((issue) => (issue.key === 'R-3' ? { ...issue, statusId: COLUMN.done, priorityOwn: 'paused' as const } : issue)),
    };
    const { body } = await readFrom<Attention>(done, '/api/attention');
    expect(body.questions.map((question) => question.id)).toEqual([2, 1]);
  });

  it('names no standing train: the demo has nothing approved, so its one train is empty', async () => {
    const { body } = await readFrom<Attention>(attentionState, '/api/attention');
    expect(body.standingTrains).toEqual([]);
  });

  it('names the runners out of usage that are still heard from', async () => {
    const { body } = await readFrom<Attention>(attentionState, '/api/attention');
    expect(body.exhaustedRunners?.map((runner) => runner.name)).toEqual(['Sprocket']);
  });
});

describe('GET /api/utilization', () => {
  const reading = (receivedAt: string) => ({ readAt: receivedAt, receivedAt, source: 'probe', probeOff: null, limits: [{ window: 'session', label: 'Session', percent: 10, resetsAt: null }] });
  const resolved = (marker: string): string => resolveSample(marker, NOW);

  it('is 204 where no runner has reported', async () => {
    const { status } = await readFrom<Utilization | null>({ ...attentionState, usage: {} }, '/api/utilization');
    expect(status).toBe(204);
  });

  it('answers the newest reading as the headline, fresh within five minutes, with the live runners', async () => {
    const usage = { Nimbus: reading(resolved(ago('2m'))), Pipette: reading(resolved(ago('1m'))) };
    const { status, body } = await readFrom<Utilization>({ ...attentionState, usage }, '/api/utilization');
    expect(status).toBe(200);
    expect(body.state).toBe('ok');
    expect(body.receivedAt).toBe(usage.Pipette.receivedAt);
    // The live ones, last heard first: Pipette 40s ago, Nimbus 20s ago, Sprocket 90s ago.
    expect(body.runners.map((runner) => [runner.name, runner.live, runner.state])).toEqual([
      ['Nimbus', true, 'ok'],
      ['Pipette', true, 'ok'],
      ['Sprocket', true, null],
    ]);
    expect(body.runners[2].limits).toBeNull();
  });

  it('is stale after five minutes, and keeps the headline runner on the panel once it is gone', async () => {
    const usage = { Quark: reading(resolved(ago('6m'))) };
    const { body } = await readFrom<Utilization>({ ...attentionState, usage }, '/api/utilization');
    expect(body.state).toBe('stale');
    expect(body.runners.map((runner) => [runner.name, runner.live])).toContainEqual(['Quark', false]);
    expect(body.runners.some((runner) => runner.name === 'Quark' && runner.state === 'stale')).toBe(true);
    expect(NOW.getTime() - Date.parse(body.receivedAt)).toBe(6 * MINUTE);
  });
});
