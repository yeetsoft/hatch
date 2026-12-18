import { TrlBar } from './TrlBar';
import { TrlDot } from './TrlDot';
import { ReadinessDetail } from './ReadinessDetail';
import { countsOf, dotLabel, dotsByLevel, lookOf, stageOfArea } from '../lib/readiness';
import { sentenceOf } from '../lib/readinessSentence';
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

/** One area as a row of the chart: its name and summary, its level and stage, the bar with its dots, and the sentence
    under it. An area under another is indented with a tree mark; a heading is its name and summary alone. Pressing
    the name, or Enter on it, opens the area's detail under the row; several rows may be open at once. */
export function ReadinessRow({
  area,
  parent,
  levels,
  open,
  onToggle,
  onReveal,
  scopeKeys,
  now,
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

  const detail = open && <ReadinessDetail area={area} levels={levels} scopeKeys={scopeKeys} now={now} id={detailId} shape={shape} />;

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
        <div className="hatch-readiness-row__bar">
          <div className="hatch-readiness-dots">
            {dotsByLevel(area).map(({ level, caps }) => (
              <span key={level} className="hatch-readiness-dots__cell" style={{ gridColumn: level }}>
                {caps.map((cap) => (
                  <ReadinessDot key={cap.id} cap={cap} onPress={() => onReveal(area.id, cap.id)} />
                ))}
              </span>
            ))}
          </div>
          <TrlBar level={area.level} counts={countsOf(area)} />
        </div>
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
          </p>
        )}
      </div>
      {detail}
    </li>
  );
}
