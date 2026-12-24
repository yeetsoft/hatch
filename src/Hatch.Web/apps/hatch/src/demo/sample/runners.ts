/* The demo's runners: four invented loops on invented machines, one in each
   state the Runners page draws. The state is never a field of its own. It is
   read from the facts - `runnerActivity` in `lib/runners.ts` judges a runner
   by its last word, what it is waiting on and what it holds - so each runner
   below is set up with the facts that make it so:

     Nimbus     holds a ticket and was heard from a moment ago       working
     Pipette    heard from a moment ago, holds nothing               idle
     Sprocket   out of usage until its account resets                waiting on usage
     Quark      not heard from for far longer than it may go quiet   gone  */

import type { Runner } from '../../types';
import { buildRunner } from './build';
import { ago, ahead } from './time';

const REPOSITORY = 'forge.example.com/comet-cafe/app';

export const runners: Runner[] = [
  buildRunner({
    name: 'Nimbus',
    where: 'Linux:/srv/comet-cafe/app',
    host: 'galley-3',
    lastSeenAt: ago('20s'),
    claimKey: 'CAFE-8',
    claimStatus: 'In Progress',
    line: 'Reading the menu component before adding the allergen row.',
    lineAt: ago('20s'),
    repositories: [REPOSITORY],
    models: ['sonnet', 'opus'],
    runs: 41,
    spent: 18.4,
    tokensUsed: 21_800_000,
    tokensLastHour: 1_900_000,
    firstSeenAt: ago('30d'),
    drives: [REPOSITORY],
    sessions: [
      {
        id: 1,
        where: 'Linux:/srv/comet-cafe/app',
        kind: 'loop',
        host: 'galley-3',
        state: 'running',
        startedAt: ago('6h'),
        lastSeenAt: ago('20s'),
        endedAt: null,
        claimKey: 'CAFE-8',
        claimStatus: 'In Progress',
        line: 'Reading the menu component before adding the allergen row.',
        agent: 'claude',
        os: 'Linux',
        exhaustedUntil: null,
        throttledUntil: null,
        passes: false,
        passesWhy: 'its agent runs with no tools',
      },
    ],
  }),
  buildRunner({
    name: 'Pipette',
    where: 'Mac:/srv/comet-cafe/app',
    host: 'bridge-1',
    lastSeenAt: ago('40s'),
    line: 'Nothing is waiting for me. I will ask again in a minute.',
    lineAt: ago('40s'),
    repositories: [REPOSITORY],
    models: ['haiku', 'sonnet', 'opus'],
    runs: 63,
    spent: 22.15,
    tokensUsed: 30_400_000,
    tokensLastHour: 300_000,
    firstSeenAt: ago('44d'),
    preferred: true,
    drives: [REPOSITORY],
  }),
  buildRunner({
    name: 'Sprocket',
    where: 'Linux:/srv/comet-cafe/spare',
    host: 'galley-5',
    lastSeenAt: ago('90s'),
    line: 'Out of usage. I will start again when the account resets.',
    lineAt: ago('90s'),
    exhaustedUntil: ahead('2h'),
    repositories: [REPOSITORY],
    models: ['sonnet'],
    runs: 27,
    spent: 11.6,
    tokensUsed: 16_100_000,
    tokensLastHour: 3_600_000,
    maxTokensPerHour: 4_000_000,
    maxTokensPerHourSource: 'runner',
    firstSeenAt: ago('20d'),
    for: 'Dev Apogee',
    yours: false,
  }),
  buildRunner({
    name: 'Quark',
    where: 'Mac:/srv/comet-cafe/laptop',
    host: 'hold-2',
    lastSeenAt: ago('2d'),
    line: 'Finished my increment and stopped.',
    lineAt: ago('2d'),
    repositories: [REPOSITORY],
    models: ['sonnet'],
    runs: 9,
    spent: 3.2,
    tokensUsed: 4_200_000,
    tokensLastHour: 0,
    firstSeenAt: ago('15d'),
    for: 'Cass Nebula',
    yours: false,
    refusesDangerous: false,
    revision: 'b3a77f0',
    sequence: 398,
    boardDrift: 'Behind',
    sourceDrift: 'Behind',
    launcherBehind: true,
  }),
];
