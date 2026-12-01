import { useId, type RefObject } from 'react';
import { Callout, useCallout } from '@hatch/ui';
import { CapabilityDot } from './CapabilityDot';
import { stageColumns, type StageCard, type StageColumn } from '../lib/capabilityStages';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionProgress } from '../types';

/**
 * Every capability of an ambition under the stage its work has reached: five
 * columns, each headed by its name and how many stand in it, an empty one
 * drawn too. Which capability stands where, and what its card says, are
 * `lib/capabilityStages`'s answers; this places them. A client reads no issue
 * key: only the team's tooltip names each epic by its key.
 */
export function AmbitionStages({ progress, reader = 'client' }: { progress: AmbitionProgress; reader?: Reader }) {
  return (
    /* One group, so one tooltip is open at a time. */
    <Callout.Group>
      <div className="hatch-capability-stages">
        {stageColumns(progress, reader).map((column) => (
          <Column key={column.stage} column={column} reader={reader} />
        ))}
      </div>
    </Callout.Group>
  );
}

function Column({ column, reader }: { column: StageColumn; reader: Reader }) {
  const headingId = useId();

  return (
    <div className="hatch-capability-stages__column">
      <h3 className="hatch-capability-stages__heading" id={headingId}>
        {column.words} <span className="hatch-capability-stages__count">{column.cards.length}</span>
      </h3>
      {column.cards.length === 0 ? (
        <p className="hatch-capability-stages__empty">No capabilities</p>
      ) : (
        <ul className="hatch-capability-stages__cards" aria-labelledby={headingId}>
          {column.cards.map((card) => (
            <li key={card.id}>
              <Card card={card} reader={reader} />
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

/** One capability's card, which takes focus so its tooltip opens from a
    keyboard too: the open epics serving it, by title. */
function Card({ card, reader }: { card: StageCard; reader: Reader }) {
  const { id, open, anchorRef, describedBy, hover, focus } = useCallout();

  return (
    <>
      <div
        className={`hatch-capability-card${card.waiting === null ? '' : ' hatch-capability-card--waiting'}`}
        ref={anchorRef as RefObject<HTMLDivElement>}
        tabIndex={0}
        aria-describedby={describedBy}
        {...hover}
        {...focus}
      >
        <CapabilityDot state={card.state} number={card.position} />
        <span className="hatch-capability-card__words">
          <span>{card.shortName}</span>
          {card.waiting !== null && <span className="hatch-capability-card__waiting">{card.waiting}</span>}
        </span>
      </div>
      <Callout id={id} anchor={anchorRef} open={open} heading={`Capability ${card.position}`}>
        {card.epics.map((epic) => (
          <p key={epic.key} className="hatch-ambition-card__tip-line">
            {reader === 'team' ? `${epic.key} ${epic.title}` : epic.title}
          </p>
        ))}
        {card.none !== null && <p className="hatch-ambition-card__tip-line">{card.none}</p>}
      </Callout>
    </>
  );
}
