import { useId, type RefObject } from 'react';
import { Callout, useCallout } from '@hatch/ui';
import { Link } from 'react-router-dom';
import { EpicChip } from './AmbitionLanes';
import { ProseClamp } from './ProseClamp';
import {
  hasLanded,
  landedHeading,
  landedGroups,
  NOTHING_LANDED,
  shippedGroups,
  storyGroups,
  type LandedBadge,
  type LandedGroup,
  type LandedStory,
  type OpenLandedEpic,
  type ShippedEpic,
  type StoryGroup,
} from '../lib/reportLanded';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionReport, Status } from '../types';

/**
 * What was delivered in the period, grouped by ambition: each shipped epic with
 * its release note and the stories under it, then each open epic with a story
 * that landed. Drawn from the report the page already read; it reads nothing.
 * Like the lanes, it draws nothing for a report that is on its way, failed or
 * empty.
 *
 * Which groups there are and their words are `lib/reportLanded`'s answers; this
 * places them.
 *
 * The print view draws it in two parts, each named by `part`: `shipped`, the
 * epics that shipped with their notes and badges, and `stories`, each
 * ambition's landed stories in one list. On paper there is nothing to press or
 * hover, so a title is plain words and a badge has its capability's statement
 * beside it.
 */
export function ReportLanded({
  report,
  reader,
  now,
  offsetMinutes,
  statuses = [],
  words = 'in these two weeks',
  part,
}: {
  report: AmbitionReport | null;
  reader: Reader;
  now: Date;
  offsetMinutes: number;
  /** The board's columns, which say where each open epic stands. Until they
      land, or where the read fails, no open epic is drawn. */
  statuses?: Status[];
  /** The period's words, which the heading says: "Landed in these two weeks". */
  words?: string;
  /** The part of the list the print view draws here; left off, the screen's whole list. */
  part?: 'shipped' | 'stories';
}) {
  const headingId = useId();

  if (report === null || report.ambitions.length === 0) return null;

  const groups = landedGroups(report.ambitions, reader, now, offsetMinutes, statuses);
  /* Only open epics landed anything, and the columns are not in hand: saying
     that nothing landed would be untrue. */
  if (groups.length === 0 && hasLanded(report.ambitions)) return null;

  const stories = part === 'stories' ? storyGroups(groups) : [];
  const drawn = part === 'shipped' ? shippedGroups(groups) : groups;
  /* A part with nothing in it is left out. Where nothing landed at all, the
     first part is the one that says so. */
  if (part === 'stories' && stories.length === 0) return null;
  if (part === 'shipped' && groups.length > 0 && drawn.length === 0) return null;

  return (
    <section className="hatch-ambition-landed" aria-labelledby={headingId}>
      <h3 className="hatch-ambition-landed__heading" id={headingId}>
        {landedHeading(words)}
      </h3>

      {groups.length === 0 ? (
        <p className="hatch-ambition-landed__none">{NOTHING_LANDED}</p>
      ) : part === 'stories' ? (
        stories.map((group) => <StoryList key={group.id} group={group} />)
      ) : (
        /* One group, so one tooltip is open at a time. */
        <Callout.Group>
          {drawn.map((group) => (
            <Group key={group.id} group={group} paper={part !== undefined} />
          ))}
        </Callout.Group>
      )}
    </section>
  );
}

function Group({ group, paper }: { group: LandedGroup; paper: boolean }) {
  return (
    <div className="hatch-ambition-landed__group">
      <Head group={group} paper={paper} />
      <ul className="hatch-ambition-landed__epics">
        {group.shipped.map((epic) => (
          <Shipped key={epic.id} epic={epic} paper={paper} />
        ))}
        {group.open.map((epic) => (
          <Open key={epic.id} epic={epic} paper={paper} />
        ))}
      </ul>
    </div>
  );
}

/** An ambition's stories on paper, with no epic between them and its head. */
function StoryList({ group }: { group: StoryGroup }) {
  return (
    <div className="hatch-ambition-landed__group">
      <Head group={group} paper />
      <Stories stories={group.stories} paper />
    </div>
  );
}

function Head({ group, paper }: { group: Pick<LandedGroup, 'title' | 'key' | 'header'>; paper: boolean }) {
  return (
    <div className="hatch-ambition-landed__head">
      <h4 className="hatch-ambition-landed__ambition">
        <Title title={group.title} issue={group.key} paper={paper} />
      </h4>
      <p className="hatch-ambition-landed__count">{group.header}</p>
    </div>
  );
}

/** A title: plain words for the client, and for the team the words and the key
    together as a link to the issue. The router keeps the tab's scope on it. On
    paper the team's words and key are there with no link. */
function Title({ title, issue, paper }: { title: string; issue: string | null; paper: boolean }) {
  if (issue === null) return <>{title}</>;

  const words = (
    <>
      {title} <span className="hatch-ambition-lane__key">{issue}</span>
    </>
  );
  if (paper) return words;

  return (
    <Link to={`/issues/${issue}`} className="hatch-ambition-landed__link">
      {words}
    </Link>
  );
}

function Shipped({ epic, paper }: { epic: ShippedEpic; paper: boolean }) {
  return (
    <li className="hatch-ambition-landed__epic">
      <div className="hatch-ambition-landed__line">
        <span className="hatch-ambition-landed__tick" aria-hidden="true">
          ✓
        </span>
        <span className="hatch-visually-hidden">Shipped</span>
        <time className="hatch-ambition-landed__day" dateTime={epic.day}>
          {epic.words}
        </time>
        <p className="hatch-ambition-landed__title">
          <Title title={epic.title} issue={epic.key} paper={paper} />
        </p>
      </div>
      {epic.note && (
        <div className="hatch-ambition-landed__note">
          <ProseClamp source={epic.note} />
        </div>
      )}
      <Badges badges={epic.badges} tone="holds" paper={paper} />
      <Stories stories={epic.stories} paper={paper} />
    </li>
  );
}

function Open({ epic, paper }: { epic: OpenLandedEpic; paper: boolean }) {
  return (
    <li className="hatch-ambition-landed__epic">
      <div className="hatch-ambition-landed__line">
        <p className="hatch-ambition-landed__title hatch-ambition-landed__title--open">
          <Title title={epic.title} issue={epic.key} paper={paper} />
        </p>
        <EpicChip stand={epic.stand} words={epic.chip} />
      </div>
      <Badges badges={epic.badges} tone="flight" paper={paper} />
      <Stories stories={epic.stories} paper={paper} />
    </li>
  );
}

function Stories({ stories, paper }: { stories: LandedStory[]; paper: boolean }) {
  if (stories.length === 0) return null;

  return (
    <ul className="hatch-ambition-landed__stories">
      {stories.map((story) => (
        <li key={story.id} className="hatch-ambition-landed__story">
          <time className="hatch-ambition-landed__day" dateTime={story.day}>
            {story.words}
          </time>
          <span className="hatch-ambition-landed__story-title">
            <Title title={story.title} issue={story.key} paper={paper} />
          </span>
        </li>
      ))}
    </ul>
  );
}

type Tone = 'holds' | 'flight';

/** The capabilities an epic serves, a numbered badge each: green where the epic
    shipped and the capability holds, blue under an open epic. */
function Badges({ badges, tone, paper }: { badges: LandedBadge[]; tone: Tone; paper: boolean }) {
  if (badges.length === 0) return null;

  return (
    <ul className="hatch-ambition-landed__badges" aria-label="Capabilities served">
      {badges.map((badge) => (
        <li key={badge.position}>
          <Badge badge={badge} tone={tone} />
          {paper && badge.statement && (
            /* The badge's own name says it to a screen reader. */
            <span className="hatch-ambition-landed__badge-words" aria-hidden="true">
              {badge.statement}
            </span>
          )}
        </li>
      ))}
    </ul>
  );
}

/** One capability's number, with its statement and state in its tooltip. */
function Badge({ badge, tone }: { badge: LandedBadge; tone: Tone }) {
  const { id, open, anchorRef, describedBy, hover, focus } = useCallout();

  return (
    <>
      <span
        className={`hatch-ambition-landed__badge hatch-ambition-landed__badge--${tone}`}
        ref={anchorRef as RefObject<HTMLSpanElement>}
        tabIndex={0}
        role="img"
        aria-label={badge.name}
        aria-describedby={describedBy}
        {...hover}
        {...focus}
      >
        <span className="hatch-ambition-landed__number">{badge.position}</span>
      </span>
      <Callout id={id} anchor={anchorRef} open={open} heading={`Capability ${badge.position}`}>
        {badge.statement && <p className="hatch-ambition-landed__tip">{badge.statement}</p>}
        {badge.state && <p className="hatch-ambition-landed__tip hatch-ambition-landed__tip-state">{badge.state}</p>}
      </Callout>
    </>
  );
}
