import { useId, type RefObject } from 'react';
import { Link } from 'react-router-dom';
import { Callout, useCallout } from '@hatch/ui';
import { Chip } from './AmbitionForecast';
import {
  capabilityDots,
  countLine,
  lastFact,
  likelyDone,
  nowChip,
  reasonLine,
  sinceStart,
  type CapabilityDot,
} from '../lib/ambitionCards';
import { forecastChip } from '../lib/ambitionForecast';
import type { Reader } from '../lib/reportSettings';
import { scopedPath } from '../lib/scope';
import type { AmbitionReport, AmbitionReportRow, Status } from '../types';

/**
 * One card for each ambition the chart has a lane for, in the chart's order:
 * what it is, which of its capabilities are delivered, what is being worked on
 * now, and when it is likely done. It is drawn from the read Report mode
 * already made and asks for nothing of its own.
 *
 * Which words each part says are `lib/ambitionCards`'s answers; this places
 * them. Under the figures, which say why there is nothing where there is
 * nothing, this draws nothing for a report that is on its way, failed or empty.
 *
 * On paper there is nothing to press or hover: a title is plain words, and the
 * capabilities that wait on a decision say so after their dots, once for each
 * run of them, so that a card with many still fits on a sheet.
 */
export function AmbitionCards({
  report,
  reader,
  now,
  offsetMinutes,
  statuses = [],
  scopeKeys = [],
  paper = false,
}: {
  report: AmbitionReport | null;
  reader: Reader;
  now: Date;
  offsetMinutes: number;
  /** The board's columns, which tell an epic being built from one up next. */
  statuses?: Status[];
  /** The projects the tab is narrowed to, kept on the link to an ambition. */
  scopeKeys?: string[];
  paper?: boolean;
}) {
  if (report === null || report.ambitions.length === 0) return null;

  return (
    /* One group, so one tooltip is open at a time. */
    <Callout.Group>
      <ul className="hatch-ambition-cards">
        {report.ambitions.map((row) => (
          <li key={row.progress.key}>
            <Card
              row={row}
              reader={reader}
              now={now}
              offsetMinutes={offsetMinutes}
              statuses={statuses}
              scopeKeys={scopeKeys}
              paper={paper}
            />
          </li>
        ))}
      </ul>
    </Callout.Group>
  );
}

function Card({
  row,
  reader,
  now,
  offsetMinutes,
  statuses,
  scopeKeys,
  paper,
}: {
  row: AmbitionReportRow;
  reader: Reader;
  now: Date;
  offsetMinutes: number;
  statuses: Status[];
  scopeKeys: string[];
  paper: boolean;
}) {
  const titleId = useId();
  const { progress } = row;
  const chip = forecastChip(row);
  const dots = capabilityDots(row, reader);
  const reason = reasonLine(row);
  const facts = [
    { label: 'Likely done', words: likelyDone(row, now, offsetMinutes) },
    { label: "Since the period's start", words: sinceStart(row, reader) },
    lastFact(row, reader, now, offsetMinutes),
  ];

  return (
    <article className="hatch-ambition-card" aria-labelledby={titleId}>
      <div className="hatch-ambition-card__head">
        <h4 className="hatch-ambition-card__title" id={titleId}>
          {paper ? (
            progress.title
          ) : (
            <Link to={scopedPath(`/issues/${progress.key}`, scopeKeys)}>{progress.title}</Link>
          )}
          {reader === 'team' && <span className="hatch-ambition-lane__key"> {progress.key}</span>}
        </h4>
        {chip && <Chip words={chip.words} tone={chip.tone} spoken />}
      </div>

      {progress.summary !== '' && <p className="hatch-ambition-card__summary">{progress.summary}</p>}

      {dots.length > 0 && (
        <ul className="hatch-ambition-card__dots" aria-label="Capabilities">
          {dots.map((dot, i) => (
            <li key={dot.id}>
              <Dot dot={dot} />
              {paper && dot.state === 'waiting' && dots[i + 1]?.state !== 'waiting' && (
                /* The dot's own name says it to a screen reader. */
                <span className="hatch-ambition-card__dot-word" aria-hidden="true">
                  {dot.stateWords}
                </span>
              )}
            </li>
          ))}
        </ul>
      )}
      <p className="hatch-ambition-card__count">{countLine(row.capabilities, reader)}</p>

      <section className="hatch-ambition-card__now" aria-label="Now">
        <h5 className="hatch-ambition-card__label">Now</h5>
        {progress.openEpics.length === 0 ? (
          <p className="hatch-ambition-card__nothing">Nothing open right now.</p>
        ) : (
          <ul className="hatch-ambition-card__epics">
            {progress.openEpics.map((epic) => {
              const epicChip = nowChip(epic, statuses, reader);

              return (
                <li key={epic.key} className="hatch-ambition-card__epic">
                  <span className="hatch-ambition-card__epic-title">
                    {epic.title}
                    {reader === 'team' && <span className="hatch-ambition-lane__key"> {epic.key}</span>}
                  </span>
                  {epicChip && (
                    <Chip
                      words={epicChip.words}
                      spoken
                      dotClass={epicChip.waiting ? 'hatch-ambition-waiting' : 'hatch-ambition-lane__epic-dot'}
                    />
                  )}
                </li>
              );
            })}
          </ul>
        )}
      </section>

      <dl className="hatch-ambition-card__facts">
        {facts.map(({ label, words }) => (
          <div key={label} className="hatch-ambition-card__fact">
            <dt>{label}</dt>
            <dd>{words}</dd>
          </div>
        ))}
      </dl>

      {reason && <p className="hatch-ambition-card__reason">{reason}</p>}
    </article>
  );
}

/** One capability's numbered dot. The number is inside it, so it is told apart
    without its colour; hovering or focusing it opens the capability's words. */
function Dot({ dot }: { dot: CapabilityDot }) {
  const { id, open, anchorRef, describedBy, hover, focus } = useCallout();

  return (
    <>
      <span
        className={`hatch-ambition-card__dot hatch-ambition-card__dot--${dot.tone}`}
        ref={anchorRef as RefObject<HTMLSpanElement>}
        tabIndex={0}
        role="img"
        aria-label={dot.label}
        aria-describedby={describedBy}
        {...hover}
        {...focus}
      >
        {dot.number}
      </span>
      <Callout id={id} anchor={anchorRef} open={open} heading={dot.heading}>
        {dot.body.map((line, i) => (
          <p key={i} className="hatch-ambition-card__tip-line">
            {line}
          </p>
        ))}
      </Callout>
    </>
  );
}
