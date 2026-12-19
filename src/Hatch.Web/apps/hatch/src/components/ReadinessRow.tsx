import { TrlBar } from './TrlBar';
import { TrlDot } from './TrlDot';
import { ReadinessDetail } from './ReadinessDetail';
import { countsOf, dotLabel, dotsByLevel, lookOf, stageOfArea } from '../lib/readiness';
import { goalCaption, goalState } from '../lib/readinessGoal';
import { sentenceOf } from '../lib/readinessSentence';
import { TOP_LEVEL } from '../lib/trl';
import { movementLabel, movementOf, noteByline } from '../lib/readinessSince';
import type { ReadinessArea, ReadinessLevel, ReadinessProject } from '../types';

/** One capability's dot in the bar's cell: a button, so a keyboard reaches what a hover shows and pressing it opens
    the area and scrolls the capability into view. Its label is the capability, its look and the epics behind it,
    said once to a screen reader and drawn as a tooltip. Sits above the row's own press with its own stacking. */
function ReadinessDot({ cap, onPress }: { cap: ReadinessArea['capabilities'][number]; onPress: () => void }) {
  const label = dotLabel(cap);

  return (
    <button
      type="button"
      className="hatch-readiness-dot"
      aria-label={label}
      data-tip={label}
      onClick={(e) => {
        e.stopPropagation();
        onPress();
      }}
    >
      <TrlDot look={lookOf(cap)} />
    </button>
  );
}

/** What an area moved from and on which day, or a dash where it has not moved. The arrow and the dash are for the
    eye: a screen reader hears the move in words, and nothing where there is none. */
function SinceCell({ area, now, offsetMinutes }: { area: ReadinessArea; now: Date; offsetMinutes: number }) {
  const moved = movementOf(area, now, offsetMinutes);

  if (moved === null) {
    return (
      <div className="hatch-readiness-row__since hatch-readiness-row__since--none">
        <span aria-hidden="true">–</span>
      </div>
    );
  }

  return (
    <div className={`hatch-readiness-row__since hatch-readiness-row__since--${moved.direction}`}>
      <span aria-hidden="true">
        {moved.direction === 'up' ? '▲' : '▼'} from {moved.from}
      </span>
      <small aria-hidden="true">{moved.day}</small>
      <span className="hatch-visually-hidden">{movementLabel(moved)}</span>
    </div>
  );
}

/** One area as a row of the chart: its name and summary, its level and stage, the bar with its dots, what moved, and
    the sentence under it. An area under another is indented with a tree mark; a heading is its name and summary alone.
    Pressing the name, or Enter on it, opens the area's detail under the row; several rows may be open at once. */
export function ReadinessRow({
  area,
  parent,
  levels,
  open,
  onToggle,
  onReveal,
  scopeKeys,
  now,
  offsetMinutes,
  shape,
}: {
  area: ReadinessArea;
  parent?: ReadinessArea;
  levels: ReadinessLevel[];
  open: boolean;
  onToggle: (areaId: number) => void;
  onReveal: (areaId: number, capabilityId: number) => void;
  scopeKeys: string[];
  now: Date;
  /** The reader's clock, minutes east of UTC. */
  offsetMinutes: number;
  /** Passed where a person may shape the areas; see ReadinessDetail. */
  shape?: { project: ReadinessProject; onChanged: () => Promise<void> | void };
}) {
  const under = parent !== undefined || area.parentId !== null;
  const classes = ['hatch-readiness-row'];
  if (under) classes.push('hatch-readiness-row--under');
  if (open) classes.push('hatch-readiness-row--open');

  const detailId = `readiness-detail-${area.id}`;
  /* The button carries the keyboard and screen-reader semantics; the line around it is pressable too, so a click
     anywhere on the row opens it, a dot's own press excepted - it stops the click reaching here. */
  const onLineClick = () => onToggle(area.id);

  const title = (
    <button type="button" className="hatch-readiness-row__title" aria-expanded={open} aria-controls={detailId}>
      {area.name}
      {parent && <span className="hatch-visually-hidden">, under {parent.name}</span>}
    </button>
  );

  const name = (
    <div className="hatch-readiness-row__name">
      {under && <span className="hatch-readiness-row__mark" aria-hidden="true" />}
      {title}
      {area.summary && <span className="hatch-readiness-row__summary">{area.summary}</span>}
    </div>
  );

  const detail = open && (
    <ReadinessDetail
      area={area}
      levels={levels}
      scopeKeys={scopeKeys}
      now={now}
      offsetMinutes={offsetMinutes}
      id={detailId}
      shape={shape}
    />
  );

  if (area.level === null) {
    return (
      <li className={`${classes.join(' ')} hatch-readiness-row--heading`}>
        <div className="hatch-readiness-row__line" onClick={onLineClick}>
          <div className="hatch-readiness-row__head">{name}</div>
        </div>
        {detail}
      </li>
    );
  }

  const stage = stageOfArea(area);
  const sentence = sentenceOf(area);
  // A heading keeps any note it had and does not draw it, so only a row with a level gets here.
  const byline = noteByline(area, now, offsetMinutes);

  return (
    <li className={classes.join(' ')}>
      <div className="hatch-readiness-row__line" onClick={onLineClick}>
        {name}
        <div className="hatch-readiness-row__level">
          <span className="hatch-readiness-row__number">{area.level}</span>
          {stage && (
            <span className={`hatch-readiness-row__stage hatch-readiness-row__stage--${stage.id}`}>{stage.word}</span>
          )}
        </div>
        <div className={area.goal ? 'hatch-readiness-row__bar hatch-readiness-row__bar--goal' : 'hatch-readiness-row__bar'}>
          {area.goal && (
            <div className="hatch-readiness-goalline" aria-hidden="true">
              <span
                className={`hatch-readiness-goalline__label hatch-readiness-goalline__label--${goalState(area.goal)}${
                  area.goal.level === TOP_LEVEL ? ' hatch-readiness-goalline__label--end' : ''
                }`}
                style={{ gridColumn: area.goal.level }}
              >
                {goalCaption(area.goal)}
              </span>
            </div>
          )}
          <div className="hatch-readiness-dots">
            {dotsByLevel(area).map(({ level, caps }) => (
              <span key={level} className="hatch-readiness-dots__cell" style={{ gridColumn: level }}>
                {caps.map((cap) => (
                  <ReadinessDot key={cap.id} cap={cap} onPress={() => onReveal(area.id, cap.id)} />
                ))}
              </span>
            ))}
          </div>
          <TrlBar level={area.level} counts={countsOf(area)} goal={area.goal} />
        </div>
        <SinceCell area={area} now={now} offsetMinutes={offsetMinutes} />
        {sentence && (
          <p className="hatch-readiness-row__sentence">
            {sentence.map((part, i) =>
              part.name ? (
                <strong key={i} className="hatch-readiness-row__capability">
                  {part.text}
                </strong>
              ) : (
                part.text
              ),
            )}
            {byline && (
              <span
                className={`hatch-readiness-row__note hatch-readiness-row__note--${area.noteStale ? 'stale' : 'fresh'}`}
              >
                <strong>{byline}</strong> {area.note}
              </span>
            )}
          </p>
        )}
      </div>
      {detail}
    </li>
  );
}
