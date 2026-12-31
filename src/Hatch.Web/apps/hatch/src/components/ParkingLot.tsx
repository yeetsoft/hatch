import { useId } from 'react';
import { BoardCard } from './BoardCard';
import { ShowAll } from './ShowAll';
import { statusVars } from '../lib/color';
import { lotCountWords, lotNote, lotWhereWords } from '../lib/parkingLot';
import type { Lot } from '../lib/parkingLot';
import type { IssueCard, Project, Status } from '../types';

/**
 * The Parking Lot, drawn as rows of the board's own grid: the strip that names
 * it, and, while open, one cell under each column that is not a done one.
 *
 * It draws the columns' card with nothing that belongs to work in hand: no
 * waiting fold, no age, no queue band and no spotlight. A card here is pressed
 * to peek and is neither dragged nor dropped on.
 */
export function ParkingLot({
  lot,
  open,
  onToggle,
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
}: {
  lot: Lot;
  open: boolean;
  onToggle: () => void;
  filtering: boolean;
  /** The key of the card the console found. */
  found: string | null;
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
  /** Press "Show all" on one column's cell. */
  onShowAll: (statusId: number) => void;
}) {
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
            </div>
          ))}
      </div>
    </>
  );
}
