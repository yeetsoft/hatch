/* What is waiting on a person, and the battery of the runners' own accounts.
   Nothing here is stored: the review column's cards, the open questions and the
   runners that are out of usage are read off the state on each request. A parked
   issue's card and question wait on nobody, so neither is listed. */

import type { Attention, ExhaustedRunner, Review, Runner, Utilization, UtilizationRunner } from '../../../types';
import { runnerActivity } from '../../../lib/runners';
import { dueParkOf, inBoardOrder } from '../cards';
import { get, json, noContent, type Route } from '../router';
import type { DemoState } from '../state';
import { isParked } from './boardHealth';
import { reviewColumns } from './columns';
import { trainsOf } from './trains';

/** Whether a reading is fresh: received within five minutes of now. */
const FRESH_MS = 5 * 60_000;

function attentionOf(state: DemoState): Attention {
  const columns = new Set(reviewColumns(state).map((status) => status.id));
  const inReview = inBoardOrder(state, state.issues.filter((issue) => columns.has(issue.statusId) && !isParked(state, issue)));
  const parked = new Set(state.issues.filter((issue) => isParked(state, issue)).map((issue) => issue.key));

  const reviews: Review[] = inReview.flatMap((issue) =>
    issue.pullRequestUrl === null
      ? []
      : [
          {
            key: issue.key,
            title: issue.title,
            type: issue.type,
            pullRequestUrl: issue.pullRequestUrl,
            buildState: 'unknown',
            holdsTrunk: null,
            trunk: null,
            playbookFilePath: null,
            dependencyFilePath: null,
          },
        ],
  );

  const exhaustedRunners: ExhaustedRunner[] = state.runners.flatMap((runner) =>
    runner.exhaustedUntil !== null && runnerActivity(runner, state.now) !== 'gone'
      ? [{ name: runner.name, where: runner.where, exhaustedUntil: runner.exhaustedUntil }]
      : [],
  );
  exhaustedRunners.sort((a, b) => Date.parse(a.exhaustedUntil) - Date.parse(b.exhaustedUntil) || a.name.localeCompare(b.name));

  // Parked questions whose day has come are on the Ballot and counted by its row alone.
  const parkedOnBallot = state.questions.filter((question) => {
    const issue = state.issues.find((candidate) => candidate.key === question.issueKey);
    return question.answers.length === 0 && issue !== undefined && dueParkOf(state, issue) !== null;
  }).length;

  return {
    reviews,
    parkedOnBallot,
    inReviewWithoutPullRequest: inReview.length - reviews.length,
    questions: state.questions
      .filter((question) => question.answers.length === 0 && !parked.has(question.issueKey))
      .sort((a, b) => Date.parse(a.askedAt) - Date.parse(b.askedAt) || a.id - b.id),
    // The sample has no conflict and no build, so the demo invents none.
    conflicts: [],
    failingBuilds: [],
    trunkBuilds: [],
    reviewsHeldBack: 0,
    exhaustedRunners,
    standingTrains: trainsOf(state)
      .trains.filter((train) => train.lamp === 'standing')
      .map((train) => train.project),
  };
}

/** When a runner was last heard from, as a number a sort can use; never is oldest. */
function lastSeen(runner: Runner): number {
  return runner.lastSeenAt === null ? 0 : Date.parse(runner.lastSeenAt);
}

/** `ok` within five minutes of now, else `stale`. */
function freshness(state: DemoState, receivedAt: string): string {
  return state.now.getTime() - Date.parse(receivedAt) <= FRESH_MS ? 'ok' : 'stale';
}

/** My own headroom: the newest reading any runner sent, and the panel of runners behind it. */
function utilizationOf(state: DemoState): Utilization | null {
  const reporting = state.runners.flatMap((runner) => {
    const reading = state.usage[runner.name];
    return reading === undefined || reading.receivedAt === null ? [] : [{ runner, reading, receivedAt: reading.receivedAt }];
  });
  reporting.sort((a, b) => Date.parse(b.receivedAt) - Date.parse(a.receivedAt));
  const headline = reporting[0];
  if (headline === undefined) return null;

  const live = (name: string): boolean => {
    const runner = state.runners.find((candidate) => candidate.name === name);
    return runner !== undefined && runnerActivity(runner, state.now) !== 'gone';
  };
  const panel: UtilizationRunner[] = [...state.runners]
    .filter((runner) => live(runner.name) || runner.name === headline.runner.name)
    .sort((a, b) => lastSeen(b) - lastSeen(a) || a.name.localeCompare(b.name))
    .map((runner) => {
      const reading = state.usage[runner.name];
      return reading === undefined
        ? { name: runner.name, live: live(runner.name), state: null, readAt: null, receivedAt: null, limits: null, source: null, probeOff: null }
        : { name: runner.name, live: live(runner.name), state: reading.receivedAt === null ? null : freshness(state, reading.receivedAt), ...reading };
    });

  const { reading, receivedAt } = headline;
  return { state: freshness(state, receivedAt), readAt: reading.readAt ?? receivedAt, receivedAt, limits: reading.limits ?? [], runners: panel };
}

export const routes: Route[] = [
  get('/api/attention', ({ state }) => json(attentionOf(state))),
  get('/api/utilization', ({ state }) => {
    const reading = utilizationOf(state);
    return reading === null ? noContent() : json(reading);
  }),
];
