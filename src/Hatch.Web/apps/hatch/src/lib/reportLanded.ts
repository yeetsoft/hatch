/* What was delivered in the report's period, by ambition, apart from the
   component that draws it: which groups, in what order, and the words in each.
   Nothing here touches React or the DOM.

   Everything comes from the one read the report already made. The order is the
   read's own: ambitions as the chart has them, shipped epics and stories newest
   first, open epics in board order. A key is carried for the team's words
   alone, so a view written for the client has none to draw. */

import { epicChip, epicStand, type EpicStand } from './ambitionEpics';
import { dayOf, dayWords } from './ambitionLanes';
import type { Reader } from './reportSettings';
import type { AmbitionProgress, AmbitionReportRow, Status } from '../types';

/** The heading over the section, in the words for the period: "Landed in these
    two weeks". */
export const landedHeading = (words: string): string => `Landed ${words}`;

/** What the section says where no epic and no story landed. */
export const NOTHING_LANDED = 'Nothing landed in this period.';

/** One capability an epic serves, as a numbered badge. */
export interface LandedBadge {
  position: number;
  /** What the capability says is true; null where the read has no capability there. */
  statement: string | null;
  /** "Delivered" or "In progress", "holds" or "in flight" for the team; null with no statement. */
  state: string | null;
  /** The badge's own accessible name. */
  name: string;
}

export interface LandedStory {
  /** The issue's key, which tells one story from another. It is not drawn. */
  id: string;
  /** The key the team reads beside the title, and links to; null for the client. */
  key: string | null;
  title: string;
  /** The reader's day it landed, `YYYY-MM-DD`, and as the chart words it. */
  day: string;
  words: string;
}

export interface ShippedEpic {
  id: string;
  key: string | null;
  title: string;
  day: string;
  words: string;
  /** The release note as stored, markdown; null where it has none. */
  note: string | null;
  /** The capabilities it serves that hold now, by number. */
  badges: LandedBadge[];
  stories: LandedStory[];
}

export interface OpenLandedEpic {
  id: string;
  key: string | null;
  title: string;
  stand: EpicStand;
  /** The words on its chip, the chart's own. */
  chip: string;
  /** The capabilities it serves, by number. */
  badges: LandedBadge[];
  stories: LandedStory[];
}

/** One ambition with something to show. */
export interface LandedGroup {
  id: string;
  key: string | null;
  title: string;
  /** "1 epic shipped, 4 stories landed", counting what the group draws. */
  header: string;
  shipped: ShippedEpic[];
  open: OpenLandedEpic[];
}

const counted = (n: number, one: string, many: string, did: string): string | null =>
  n === 0 ? null : `${n} ${n === 1 ? one : many} ${did}`;

/** A group's count. A part that counts none is left out. */
export function landedHeader(epics: number, stories: number): string {
  return [counted(epics, 'epic', 'epics', 'shipped'), counted(stories, 'story', 'stories', 'landed')]
    .filter(Boolean)
    .join(', ');
}

/**
 * Whether any ambition has something landed to show, which needs no columns to
 * answer. It tells "nothing landed" from "the open epics are still waiting on
 * the board's columns".
 */
export function hasLanded(rows: readonly AmbitionReportRow[]): boolean {
  return rows.some(({ progress }) => {
    const { epics, stories } = progress.period;

    return epics.length > 0 || stories.some((story) => progress.openEpics.some((epic) => epic.key === story.epicKey));
  });
}

/** An ambition's landed stories in one list, whichever epic each is under. */
export interface StoryGroup {
  id: string;
  key: string | null;
  title: string;
  header: string;
  stories: LandedStory[];
}

/** The groups with an epic that shipped, each epic without the stories under
    it: the first part of the print view's list. A group keeps its whole count. */
export function shippedGroups(groups: readonly LandedGroup[]): LandedGroup[] {
  return groups
    .filter((group) => group.shipped.length > 0)
    .map((group) => ({ ...group, shipped: group.shipped.map((epic) => ({ ...epic, stories: [] })), open: [] }));
}

/** Every story of each group, under whichever epic, newest day first as an
    epic's own are. A group with none is left out. */
export function storyGroups(groups: readonly LandedGroup[]): StoryGroup[] {
  return groups.flatMap(({ id, key, title, header, shipped, open }) => {
    const stories = [...shipped, ...open]
      .flatMap((epic) => epic.stories)
      .sort((a, b) => b.day.localeCompare(a.day));

    return stories.length === 0 ? [] : [{ id, key, title, header, stories }];
  });
}

type Capability = AmbitionProgress['capabilities'][number];

function stateWords(capability: Capability, reader: Reader): string {
  const delivered = capability.state === 'delivered';

  if (reader === 'team') return delivered ? 'holds' : 'in flight';

  return delivered ? 'Delivered' : 'In progress';
}

function badges(positions: readonly number[], capabilities: readonly Capability[], reader: Reader): LandedBadge[] {
  return [...positions]
    .sort((a, b) => a - b)
    .map((position) => {
      const capability = capabilities.find((c) => c.position === position);
      if (!capability) return { position, statement: null, state: null, name: `Capability ${position}` };

      const state = stateWords(capability, reader);

      return {
        position,
        statement: capability.statement,
        state,
        name: `Capability ${position}: ${capability.statement}, ${state}`,
      };
    });
}

/**
 * One group for each ambition with an epic that shipped in the period, or a
 * story that landed under an open one. With no columns no open epic is drawn,
 * as on the lanes: its chip cannot say where it stands.
 */
export function landedGroups(
  rows: readonly AmbitionReportRow[],
  reader: Reader,
  now: Date,
  offsetMinutes: number,
  statuses: readonly Status[],
): LandedGroup[] {
  const today = dayOf(now.getTime(), offsetMinutes);
  const keyFor = (key: string) => (reader === 'team' ? key : null);
  const landedOn = (closedAt: string) => {
    const day = dayOf(Date.parse(closedAt), offsetMinutes);

    return { day, words: dayWords(day, today) };
  };

  return rows.flatMap(({ progress }) => {
    const { period, openEpics, capabilities } = progress;
    const storiesUnder = (epicKey: string): LandedStory[] =>
      period.stories
        .filter((story) => story.epicKey === epicKey)
        .map(({ key, title, closedAt }) => ({ id: key, key: keyFor(key), title, ...landedOn(closedAt) }));

    const shipped: ShippedEpic[] = period.epics.map((epic) => ({
      id: epic.key,
      key: keyFor(epic.key),
      title: epic.title,
      ...landedOn(epic.closedAt),
      note: epic.releaseNote?.trim() || null,
      badges: badges(epic.servesHolding, capabilities, reader),
      stories: storiesUnder(epic.key),
    }));

    const open: OpenLandedEpic[] =
      statuses.length === 0
        ? []
        : openEpics.flatMap((epic) => {
            const stories = storiesUnder(epic.key);
            if (stories.length === 0) return [];

            const stand = epicStand(epic, statuses);

            return [
              {
                id: epic.key,
                key: keyFor(epic.key),
                title: epic.title,
                stand,
                chip: epicChip(epic, stand, reader),
                badges: badges(epic.serves, capabilities, reader),
                stories,
              },
            ];
          });

    if (shipped.length === 0 && open.length === 0) return [];

    const landed = [...shipped, ...open].reduce((sum, epic) => sum + epic.stories.length, 0);

    return [
      {
        id: progress.key,
        key: keyFor(progress.key),
        title: progress.title,
        header: landedHeader(shipped.length, landed),
        shipped,
        open,
      },
    ];
  });
}
