/* What the Progress section's stage view says, apart from the component that
   draws it: the five columns, the card in each, and which of the section's two
   views the browser was left on. Nothing here touches React, and nothing here
   asks the server or works a stage out: a capability's stage and the colour of
   its dot are both the read's. */

import { stateWords } from './ambitionCards';
import type { Reader } from './reportSettings';
import type { AmbitionProgress, CapabilityStage, CapabilityState } from '../types';

/** The columns, left to right: how far along the work is. */
const STAGES: readonly CapabilityStage[] = ['not_started', 'planned', 'building', 'in_review', 'delivered'];

/** What each stage is called: to a client, and in the board's own words. */
const WORDS: Record<CapabilityStage, Record<Reader, string>> = {
  not_started: { client: 'Not started', team: 'Not started' },
  planned: { client: 'Planned', team: 'Carved' },
  building: { client: 'Building', team: 'In flight' },
  in_review: { client: 'In review', team: 'In review' },
  delivered: { client: 'Delivered', team: 'Holds' },
};

export function stageWords(stage: CapabilityStage, reader: Reader): string {
  return WORDS[stage][reader];
}

/** One capability's card in a column. */
export interface StageCard {
  id: number;
  position: number;
  shortName: string;
  state: CapabilityState;
  /** "Waiting on a decision" (the board's "Waiting on a person"), or null where it does not wait. */
  waiting: string | null;
  /** The open epics serving it, in the read's order. */
  epics: { key: string; title: string }[];
  /** What the tooltip says where `epics` is empty; otherwise null. */
  none: string | null;
}

export interface StageColumn {
  stage: CapabilityStage;
  words: string;
  /** In position order. */
  cards: StageCard[];
}

/** Always five columns, in order, an empty one included. */
export function stageColumns(progress: AmbitionProgress, reader: Reader): StageColumn[] {
  const titles = new Map(progress.openEpics.map((epic) => [epic.key, epic.title]));
  const capabilities = [...progress.capabilities].sort((a, b) => a.position - b.position);

  return STAGES.map((stage) => ({
    stage,
    words: stageWords(stage, reader),
    cards: capabilities
      .filter((capability) => capability.stage === stage)
      .map((capability) => {
        const epics = capability.epicKeys.flatMap((key) => {
          const title = titles.get(key);

          return title === undefined ? [] : [{ key, title }];
        });
        const none =
          stage === 'delivered'
            ? `${stageWords('delivered', reader)}. No open epic serves it.`
            : 'No open epic serves it yet.';

        return {
          id: capability.id,
          position: capability.position,
          shortName: capability.shortName,
          state: capability.state,
          waiting: capability.state === 'waiting' ? stateWords('waiting', reader) : null,
          epics,
          none: epics.length === 0 ? none : null,
        };
      }),
  }));
}

/** The Progress section's two views: the chart over time, or the stage columns. */
export type ProgressView = 'time' | 'stage';

/** Where the choice is persisted: one for every ambition. */
export const PROGRESS_VIEW_STORAGE_KEY = 'hatch.ambition.progress.view';

/** The stored view: `time`, the chart, unless the browser stored `stage`.
    Anything else, and a store that throws (a partitioned or locked-down
    context), reads as `time`. */
export function readProgressView(): ProgressView {
  try {
    return window.localStorage.getItem(PROGRESS_VIEW_STORAGE_KEY) === 'stage' ? 'stage' : 'time';
  } catch {
    /* See above. */
  }
  return 'time';
}

/** Persists the choice. A store that cannot be written is not worth
    surfacing: the choice holds until the next reload. */
export function writeProgressView(view: ProgressView): void {
  try {
    window.localStorage.setItem(PROGRESS_VIEW_STORAGE_KEY, view);
  } catch {
    /* See above. */
  }
}
