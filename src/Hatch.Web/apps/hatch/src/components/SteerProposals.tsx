/* The waiting proposals as rows of the Steer list: their head, one row for each and the pitch a row holds open. A desk
   opens it under the row and a phone in a sheet. */

import { Fragment, memo, useState } from 'react';
import type { MouseEvent, ReactNode } from 'react';
import { Modal } from '@hatch/ui';
import { rowKey } from '../lib/areaSelection';
import { agentsWords, askedWords, sourceWords } from '../lib/pitches';
import { proposalsHead } from '../lib/steerProposals';
import { useNearViewport } from '../lib/useNearViewport';
import type { ReadinessAreaRow } from '../types';

export function ProposalsHead({ waiting }: { waiting: number }) {
  return <h2 className="hatch-steer-proposals__head">{proposalsHead(waiting)}</h2>;
}

export function ProposalRows({
  rows,
  openId,
  phone,
  keyed,
  selected,
  onTick,
  onOpen,
  open,
}: {
  rows: ReadinessAreaRow[];
  /** The pitch held open, or null. */
  openId: number | null;
  phone: boolean;
  /** Each row says its project's key. */
  keyed: boolean;
  selected: ReadonlySet<string>;
  /** Where a person may tick a row, as the area rows are ticked. */
  onTick?: (key: string, shift: boolean) => void;
  /** A row was pressed: its pitch to open, or null to close the open one. */
  onOpen: (id: number | null) => void;
  /** The open pitch, drawn under its row or in the sheet. */
  open: ReactNode;
}) {
  return (
    <ul className="hatch-steer-list hatch-steer-proposals" aria-label="Proposals">
      {rows.map((row) => {
        const isOpen = row.id === openId;
        return (
          <Fragment key={row.id}>
            <ProposalRow
              row={row}
              keyed={keyed}
              isOpen={isOpen}
              onOpen={onOpen}
              onTick={onTick}
              ticked={selected.has(rowKey(row))}
            />
            {isOpen &&
              (phone ? (
                <Modal open title="Proposal" onClose={() => onOpen(null)}>
                  {open}
                </Modal>
              ) : (
                <li className="hatch-steer-proposals__open">{open}</li>
              ))}
          </Fragment>
        );
      })}
    </ul>
  );
}

const ProposalRow = memo(function ProposalRow({
  row,
  keyed,
  isOpen,
  onOpen,
  onTick,
  ticked,
}: {
  row: ReadinessAreaRow;
  keyed: boolean;
  isOpen: boolean;
  onOpen: (id: number | null) => void;
  onTick?: (key: string, shift: boolean) => void;
  ticked: boolean;
}) {
  const [el, setEl] = useState<HTMLLIElement | null>(null);
  const near = useNearViewport(el, rowKey(row));
  const pitch = row.proposal;
  const agents = pitch && agentsWords(pitch.agents);
  const asked = pitch && askedWords(pitch.asked);

  const classes = ['hatch-steer-row', 'hatch-steer-proposal'];
  if (ticked) classes.push('hatch-steer-row--ticked');

  /* The title's button carries the keyboard and the screen reader, and its press reaches here as the line's does. */
  const onClick = (e: MouseEvent<HTMLLIElement>) => {
    if ((e.target as Element).closest('a, input, label')) return;
    if (window.getSelection()?.toString()) return;
    onOpen(isOpen ? null : row.id);
  };

  return (
    <li ref={setEl} className={classes.join(' ')} onClick={onClick}>
      {onTick && (
        <label className="hatch-steer-row__tick">
          <input
            type="checkbox"
            checked={ticked}
            onChange={() => undefined}
            onClick={(e) => onTick(rowKey(row), e.shiftKey)}
          />
          <span className="hatch-visually-hidden">Select {row.name}</span>
        </label>
      )}
      <div className="hatch-steer-row__main hatch-steer-proposal__main">
        {row.level != null && <span className="hatch-steer-pill hatch-steer-pill--climbing">Level {row.level}</span>}
        {/* The title is somebody else's text: a text child, never markdown. */}
        <button type="button" className="hatch-steer-proposal__title" aria-expanded={isOpen}>
          {row.name}
        </button>
        {keyed && <span className="hatch-steer-row__project">{row.projectKey}</span>}
        {near && pitch && (
          <span className="hatch-steer-proposal__about">
            <span>{sourceWords(pitch)}</span>
            {agents && <span>{agents}</span>}
            {asked && <span>{asked}</span>}
          </span>
        )}
      </div>
    </li>
  );
});
