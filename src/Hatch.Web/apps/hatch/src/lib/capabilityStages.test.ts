import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  PROGRESS_VIEW_STORAGE_KEY,
  readProgressView,
  stageColumns,
  stageWords,
  writeProgressView,
} from './capabilityStages';
import type { AmbitionProgress, AmbitionProgressCapability, CapabilityStage } from '../types';

const capability = (position: number, over: Partial<AmbitionProgressCapability> = {}): AmbitionProgressCapability => ({
  id: position * 10,
  position,
  shortName: `Part ${position}`,
  statement: `Part ${position} works`,
  stage: 'not_started',
  state: 'not-started',
  waitsOnPerson: false,
  epicKeys: [],
  ...over,
});

const epic = (key: string, title: string) => ({ key, title }) as AmbitionProgress['openEpics'][number];

const progress = (
  capabilities: AmbitionProgressCapability[],
  openEpics: AmbitionProgress['openEpics'] = [],
): AmbitionProgress => ({ capabilities, openEpics }) as AmbitionProgress;

const STAGES: CapabilityStage[] = ['not_started', 'planned', 'building', 'in_review', 'delivered'];

describe('stageWords', () => {
  it('says the client’s five', () => {
    expect(STAGES.map((s) => stageWords(s, 'client'))).toEqual([
      'Not started',
      'Planned',
      'Building',
      'In review',
      'Delivered',
    ]);
  });

  it('says the board’s five', () => {
    expect(STAGES.map((s) => stageWords(s, 'team'))).toEqual([
      'Not started',
      'Carved',
      'In flight',
      'In review',
      'Holds',
    ]);
  });
});

describe('stageColumns', () => {
  it('is always five columns, in order, with none in them', () => {
    const columns = stageColumns(progress([]), 'client');

    expect(columns.map((c) => c.stage)).toEqual(STAGES);
    expect(columns.map((c) => c.words)).toEqual(['Not started', 'Planned', 'Building', 'In review', 'Delivered']);
    expect(columns.flatMap((c) => c.cards)).toEqual([]);
  });

  it('puts each capability in the column of its stage, in position order', () => {
    const columns = stageColumns(
      progress([
        capability(4, { stage: 'building' }),
        capability(1, { stage: 'delivered', state: 'delivered' }),
        capability(2, { stage: 'building' }),
        capability(3),
      ]),
      'client',
    );

    expect(columns.map((c) => c.cards.map((card) => card.position))).toEqual([[3], [], [2, 4], [], [1]]);
  });

  it('takes the stage and the state from the read, deriving neither', () => {
    /* A pair the server would not make: it is drawn as read all the same. */
    const columns = stageColumns(progress([capability(1, { stage: 'in_review', state: 'delivered' })]), 'client');

    expect(columns[3].cards).toHaveLength(1);
    expect(columns[3].cards[0].state).toBe('delivered');
  });

  it('says a waiting capability waits, to each reader, in whichever column', () => {
    const read = progress([
      capability(1, { stage: 'building', state: 'waiting' }),
      capability(2, { stage: 'building', state: 'in-progress' }),
    ]);

    expect(stageColumns(read, 'client')[2].cards.map((c) => c.waiting)).toEqual(['Waiting on a decision', null]);
    expect(stageColumns(read, 'team')[2].cards.map((c) => c.waiting)).toEqual(['Waiting on a person', null]);
  });

  it('names the open epics serving a card by title, in the read’s order, skipping a key it does not know', () => {
    const columns = stageColumns(
      progress(
        [capability(1, { stage: 'planned', epicKeys: ['AER-3', 'AER-9', 'AER-2'] })],
        [epic('AER-2', 'A form for orders'), epic('AER-3', 'Order mail')],
      ),
      'client',
    );
    const [card] = columns[1].cards;

    expect(card.epics).toEqual([
      { key: 'AER-3', title: 'Order mail' },
      { key: 'AER-2', title: 'A form for orders' },
    ]);
    expect(card.none).toBeNull();
  });

  it('says that a delivered capability with no open epic is delivered', () => {
    const columns = stageColumns(progress([capability(1, { stage: 'delivered', state: 'delivered' })]), 'client');

    expect(columns[4].cards[0].none).toBe('Delivered. No open epic serves it.');
  });

  it('says a delivered capability with no open epic holds, to the team', () => {
    const columns = stageColumns(progress([capability(1, { stage: 'delivered', state: 'delivered' })]), 'team');

    expect(columns[4].cards[0].none).toBe('Holds. No open epic serves it.');
  });

  it('says that no open epic serves any other yet', () => {
    const columns = stageColumns(progress([capability(1)]), 'client');

    expect(columns[0].cards[0].none).toBe('No open epic serves it yet.');
  });

  it('names a delivered capability’s open epic where one still serves it', () => {
    const columns = stageColumns(
      progress(
        [capability(1, { stage: 'delivered', state: 'delivered', epicKeys: ['AER-2'] })],
        [epic('AER-2', 'A form for orders')],
      ),
      'client',
    );

    expect(columns[4].cards[0].epics.map((e) => e.title)).toEqual(['A form for orders']);
    expect(columns[4].cards[0].none).toBeNull();
  });
});

/** A localStorage that holds what it is given, and can be made to throw - the
    same stub boardStrip.test.ts uses. */
function stubStorage(initial: Record<string, string> = {}, throws = false) {
  const data = { ...initial };
  const storage = {
    getItem: (k: string) => {
      if (throws) throw new Error('blocked');
      return k in data ? data[k] : null;
    },
    setItem: (k: string, v: string) => {
      if (throws) throw new Error('blocked');
      data[k] = v;
    },
  };
  vi.stubGlobal('window', { localStorage: storage });
  return data;
}

describe('the view', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('is kept under one key for every ambition', () => {
    expect(PROGRESS_VIEW_STORAGE_KEY).toBe('hatch.ambition.progress.view');
  });

  it('is over time on a first visit', () => {
    stubStorage();

    expect(readProgressView()).toBe('time');
  });

  it('reads back what was written, both ways', () => {
    const data = stubStorage();

    writeProgressView('stage');
    expect(data[PROGRESS_VIEW_STORAGE_KEY]).toBe('stage');
    expect(readProgressView()).toBe('stage');

    writeProgressView('time');
    expect(data[PROGRESS_VIEW_STORAGE_KEY]).toBe('time');
    expect(readProgressView()).toBe('time');
  });

  it('reads anything but stage as over time', () => {
    for (const stored of ['', 'time', 'chart', 'STAGE', 'true']) {
      stubStorage({ [PROGRESS_VIEW_STORAGE_KEY]: stored });
      expect(readProgressView()).toBe('time');
    }
  });

  it('is over time when the store throws, and a write swallows the throw', () => {
    stubStorage({}, true);

    expect(readProgressView()).toBe('time');
    expect(() => writeProgressView('stage')).not.toThrow();
  });
});
