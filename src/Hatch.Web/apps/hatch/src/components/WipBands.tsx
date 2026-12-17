import { Fragment, type RefObject } from 'react';
import { Link } from 'react-router-dom';
import { Callout, Text, useCallout } from '@hatch/ui';
import { meterParts, parkedHidden, tightest } from '../lib/wip';
import type { MeterPart, WipRun } from '../lib/wip';
import type { Wip, WipSlice } from '../types';

/** The parked issues a slice's callout lists: the key as a link, the title
    and why, ending in a count of however many sit past what the reader may
    see. A component of its own so it can be read directly - the callout
    around it draws nothing while closed. */
export function ParkedList({ slice }: { slice: WipSlice }) {
  const hidden = parkedHidden(slice);

  return (
    <ul className="hatch-wip-parked-list">
      {slice.parkedIssues.map((issue) => (
        <li key={issue.key}>
          <Link to={`/issues/${issue.key}`}>{issue.key}</Link> {issue.title} - {issue.why}
        </li>
      ))}
      {hidden > 0 && (
        <Text as="li" tone="muted">
          {hidden} more outside your scope
        </Text>
      )}
    </ul>
  );
}

/** The hoverable/focusable parenthetical that opens the slice's parked
    issues. */
function ParkedAside({ slice, words }: { slice: WipSlice; words: string }) {
  const { id, open, anchorRef, describedBy, hover, focus } = useCallout();

  return (
    <>
      <span
        className="hatch-wip-aside"
        ref={anchorRef as RefObject<HTMLSpanElement>}
        tabIndex={0}
        aria-describedby={describedBy}
        {...hover}
        {...focus}
      >
        {` (${words})`}
      </span>
      <Callout id={id} anchor={anchorRef} open={open} heading={`Parked (${slice.parked})`}>
        <ParkedList slice={slice} />
      </Callout>
    </>
  );
}

/** One limited slice's own text, with its parenthetical - plain where the
    slice has nothing parked, a `ParkedAside` where it does. */
function SlicePart({ part }: { part: MeterPart }) {
  return (
    <>
      {part.prefix}
      {part.load} of {part.limit}
      {part.words && (part.slice.parked > 0 ? <ParkedAside slice={part.slice} words={part.words} /> : ` (${part.words})`)}
      {part.state}
    </>
  );
}

/**
 * The band across the WIP section's columns: one per run, so a section split
 * by a column outside it reads as two bands sharing the same meter. Drawn
 * nothing where there is no section, nothing of it survived onto this board's
 * drawn columns (see lib/wip.ts's `runs`), or no slice has a limit.
 */
export function WipBands({ runs, section, loads }: { runs: WipRun[]; section: Wip | null; loads: number[] }) {
  const tint = section ? tightest(section, loads) : null;
  if (!section || runs.length === 0 || tint === null) return null;

  const parts = meterParts(section, loads);
  const previewing = section.slices.some((slice, i) => slice.limit !== null && loads[i] !== slice.load);

  return (
    <>
      {runs.map((run) => (
        <div
          key={run.start}
          className={`hatch-wip-band hatch-wip-${tint}${previewing ? ' hatch-wip-preview' : ''}`}
          style={{ gridColumn: `${run.start + 1} / span ${run.statusIds.length}` }}
        >
          WIP{' '}
          {parts.map((part, i) => (
            <Fragment key={i}>
              {i > 0 ? ' · ' : ''}
              <SlicePart part={part} />
            </Fragment>
          ))}
        </div>
      ))}
    </>
  );
}
