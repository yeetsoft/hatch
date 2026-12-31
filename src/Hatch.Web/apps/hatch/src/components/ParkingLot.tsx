import { useId } from 'react';
import { BoardCard } from './BoardCard';
import { ShowAll } from './ShowAll';
import { StatusDot } from './StatusPill';
import { statusVars } from '../lib/color';
import { lotCountWords, lotNote, lotWhereWords } from '../lib/parkingLot';
import type { Lot, LotCell } from '../lib/parkingLot';
import { lotGroups } from '../lib/phoneBoard';
import type { IssueCard, Project, Status } from '../types';

interface LotProps {
  lot: Lot;
  open: boolean;
  onToggle: () => void;
  filtering: boolean;
  /** The key of the card the console found. */
  found: string | null;
  /** What a press on a card does on the full board. */
  onPeek: (card: IssueCard) => void;
  projectsByKey: Map<string, Project>;
  showProjectMark: boolean;
  statuses: Status[];
  /** Each epic's carried stories by epic key. */
  stories: Map<string, IssueCard[]>;
  collapsedEpics: Set<string>;
  onToggleEpic: (key: string) => void;
  awaiting: Set<string>;
  trimmedByEpic: Map<string, number>;
  /** Press "Show all" on one column's parked cards. */
  onShowAll: (statusId: number) => void;
}

/**
 * One column's parked cards, and its "Show all". The columns' card with nothing
 * that belongs to work in hand: no waiting fold, no age, no queue band and no
 * spotlight, and neither dragged nor dropped on. Without `onPeek` a press opens
 * the issue, as in a stacked column.
 */
function CellCards({
  cell,
  filtering,
  found,
  onPeek,
  projectsByKey,
  showProjectMark,
  statuses,
  stories,
  collapsedEpics,
  onToggleEpic,
  awaiting,
  trimmedByEpic,
  onShowAll,
}: Omit<LotProps, 'lot' | 'open' | 'onToggle' | 'onPeek'> & { cell: LotCell; onPeek?: (card: IssueCard) => void }) {
  return (
    <>
      {cell.cards.map((card) => (
        <BoardCard
          key={card.key}
          fixed
          card={card}
          depth={card.depth}
          found={found === card.key}
          onPeek={onPeek}
          project={showProjectMark ? (projectsByKey.get(card.projectKey) ?? null) : null}
          statuses={statuses}
          stories={stories.get(card.key)}
          trimmed={trimmedByEpic.get(card.key) ?? 0}
          collapsed={collapsedEpics.has(card.key)}
          onToggle={onToggleEpic}
          awaitsHuman={awaiting.has(card.key)}
        />
      ))}
      <ShowAll
        unloaded={cell.unloaded}
        total={cell.total}
        filtering={filtering}
        onShowAll={() => onShowAll(cell.status.id)}
      />
    </>
  );
}

/**
 * The Parking Lot, drawn as rows of the board's own grid: the strip that names
 * it, and, while open, one cell under each column that is not a done one. A card
 * here is pressed to peek.
 */
export function ParkingLot({ lot, open, onToggle, ...cards }: LotProps) {
  const cellsId = useId();

  return (
    <>
      <button type="button" className="hatch-lot-head" aria-expanded={open} aria-controls={cellsId} onClick={onToggle}>
        <span className="hatch-lot-chevron" aria-hidden="true">
          {open ? '▾' : '▸'}
        </span>
        <span className="hatch-column-name hatch-lot-name">Parking Lot</span>
        <span className="hatch-column-count hatch-lot-count">{lotCountWords(lot.count)}</span>
        <span className="hatch-lot-where">{lotWhereWords(lot.where)}</span>
        <span className="hatch-lot-note">{lotNote(lot.everything)}</span>
      </button>

      {/* No box of its own (display: contents), so each cell is an item of the board's grid. */}
      <div id={cellsId} className="hatch-lot-cells">
        {open &&
          lot.cells.map((cell) => (
            <div
              key={cell.status.id}
              className={`hatch-lot-cell${cell.cards.length === 0 && cell.unloaded === 0 ? ' hatch-lot-cell--empty' : ''}`}
              style={{ ...statusVars(cell.status.color), gridColumn: cell.track + 1 }}
              role="group"
              aria-label={`Parked in ${cell.status.name}`}
            >
              <CellCards cell={cell} {...cards} />
            </div>
          ))}
      </div>
    </>
  );
}

/**
 * The Parking Lot on the stacked board: one more section after the last column,
 * closed until pressed, its cards grouped by the column they stand in. Not a
 * column, so it wears no column's colour and takes no drop. `onPeek` is left
 * alone: a tap opens the issue.
 */
export function PhoneParkingLot({ lot, open, onToggle, onPeek: _onPeek, ...cards }: LotProps) {
  return (
    <details
      className="hatch-lot-section"
      open={open}
      // Fired for an `open` set from here as well as for a press, so only a
      // difference is a press.
      onToggle={(e) => {
        if (e.currentTarget.open !== open) onToggle();
      }}
    >
      <summary className="hatch-column-head">
        <span className="hatch-column-name">Parking Lot</span>
        <span className="hatch-column-count">{lotCountWords(lot.count)}</span>
      </summary>

      {open && (
        <div className="hatch-column-cards">
          {lotGroups(lot).map((group) => (
            <div
              key={group.status.id}
              className="hatch-lot-group"
              style={statusVars(group.status.color)}
              role="group"
              aria-label={`Parked in ${group.status.name}`}
            >
              <div className="hatch-lot-group-head">
                <StatusDot status={group.status} />
                <span className="hatch-lot-group-name">{group.status.name}</span>
                <span className="hatch-lot-group-count">{group.count}</span>
              </div>
              <CellCards cell={group} {...cards} />
            </div>
          ))}
        </div>
      )}
    </details>
  );
}
