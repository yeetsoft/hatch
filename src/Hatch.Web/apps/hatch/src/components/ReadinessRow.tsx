import { TrlBar } from './TrlBar';
import { TrlDot } from './TrlDot';
import { countsOf, dotLabel, dotsByLevel, lookOf, stageOfArea } from '../lib/readiness';
import { sentenceOf } from '../lib/readinessSentence';
import type { ReadinessArea } from '../types';

/** One capability's dot in the bar's cell: focusable, so a keyboard reaches what a hover shows. Its label is the
    capability, its look and the epics behind it, said once to a screen reader and drawn as a tooltip. */
function ReadinessDot({ cap }: { cap: ReadinessArea['capabilities'][number] }) {
  const label = dotLabel(cap);

  return (
    <span className="hatch-readiness-dot" tabIndex={0} role="img" aria-label={label} data-tip={label}>
      <TrlDot look={lookOf(cap)} />
    </span>
  );
}

/** One area as a row of the chart: its name and summary, its level and stage, the bar with its dots, and the sentence
    under it. An area under another is indented with a tree mark; a heading is its name and summary alone. */
export function ReadinessRow({ area, parent }: { area: ReadinessArea; parent?: ReadinessArea }) {
  const under = parent !== undefined || area.parentId !== null;
  const classes = ['hatch-readiness-row'];
  if (under) classes.push('hatch-readiness-row--under');

  const name = (
    <div className="hatch-readiness-row__name">
      {under && <span className="hatch-readiness-row__mark" aria-hidden="true" />}
      <span className="hatch-readiness-row__title">
        {area.name}
        {parent && <span className="hatch-visually-hidden">, under {parent.name}</span>}
      </span>
      {area.summary && <span className="hatch-readiness-row__summary">{area.summary}</span>}
    </div>
  );

  if (area.level === null) {
    return (
      <li className={`${classes.join(' ')} hatch-readiness-row--heading`}>
        <div className="hatch-readiness-row__head">{name}</div>
      </li>
    );
  }

  const stage = stageOfArea(area);
  const sentence = sentenceOf(area);

  return (
    <li className={classes.join(' ')}>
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
                <ReadinessDot key={cap.id} cap={cap} />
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
    </li>
  );
}
