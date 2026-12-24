import { STAGES } from '../lib/trl';
import { levelOf } from '../lib/readiness';
import { labelOf, levelsOf, renamedCount, stagesOf } from '../lib/readinessLadder';
import type { ScaleLevel } from '../lib/readinessLadder';
import type { ReadinessLadder, ReadinessLevel, ReadinessStage } from '../types';

/** The project whose levels are shown, where one is on its own: a ladder makes About its own. */
export interface ScaleProject {
  name: string;
  ladder: ReadinessLadder | null | undefined;
}

/** *It renames 4 of the nine.* or *It renames none of the nine.* */
const renamesWords = (ladder: ReadinessLadder): string => {
  const n = renamedCount(ladder);
  return `It renames ${n === 0 ? 'none' : n} of the nine.`;
};

const stageClass = (word: string): string => STAGES.find((s) => s.word === word)?.id ?? 'concept';

/** The scale, opened in place: the four stages, then the nine levels with their stage, meaning, proof and the count
    of areas standing at each. Level 0 is a line below. A `<details>`, so it holds no state of its own. */
export function ReadinessScale({
  levels: houseLevels,
  stages: houseStages,
  counts,
  paper,
  project,
}: {
  levels: ReadinessLevel[];
  stages: ReadinessStage[];
  /** Areas at each level, 0 to 9. */
  counts: number[];
  /** Drawn for paper: the scale laid open, with no toggle, no count of areas and no level 0 line. */
  paper?: boolean;
  /** Where one project is shown on its own and has a ladder, About is that project's own levels: its names, its
      meanings, how many it renames. With none, or with several projects, it is the house scale. */
  project?: ScaleProject;
}) {
  const ladder = project?.ladder ?? null;
  const levels = levelsOf(houseLevels, ladder);
  const stages = stagesOf(houseStages, ladder);
  const own = ladder !== null && project !== undefined ? { name: project.name, ladder } : undefined;
  if (paper) return <PaperScale levels={levels} stages={stages} own={own} />;

  const label = labelOf(ladder);
  const zero = levelOf(levels, 0);
  const count = (n: number) => (counts[n] > 0 ? counts[n] : '–');

  return (
    <section className="hatch-readiness-about" aria-labelledby="about-trl-heading">
      <p className="hatch-readiness-about__lead">
        {own ? (
          <>
            <strong id="about-trl-heading">About {own.name}&rsquo;s levels.</strong> These are {own.name}&rsquo;s own
            levels, 1 to 9. {renamesWords(own.ladder)} An area stands at a level when every capability written at or
            below it holds. Stages: {stages.map((s) => `${s.name} ${rangeWords(s)}`).join(' · ')}.
          </>
        ) : (
          <>
            <strong id="about-trl-heading">About TRL.</strong> Technology Readiness Level is NASA&rsquo;s nine-step
            maturity scale, from an idea on paper (1) to proven in operation (9). An area stands at a level when every
            capability written at or below it holds. Stages: {stages.map((s) => `${s.name} ${rangeWords(s)}`).join(' · ')}.
          </>
        )}
      </p>

      <details id="about-trl" className="hatch-readiness-scale">
        <summary className="hatch-readiness-scale__toggle">
          <span className="hatch-readiness-scale__show">Show the scale</span>
          <span className="hatch-readiness-scale__hide">Hide the scale</span>
        </summary>

        <table className="hatch-readiness-scale__table">
          <thead>
            <tr>
              <th scope="col">{label}</th>
              <th scope="col">Name</th>
              <th scope="col">Stage</th>
              <th scope="col">{own ? 'What it means' : 'What it means for software'}</th>
              <th scope="col">What proves it</th>
              <th scope="col">Areas</th>
            </tr>
          </thead>
          <tbody>
            {levels
              .filter((l) => l.level > 0)
              .map((l) => (
                <tr key={l.level}>
                  <td className="hatch-readiness-scale__number">{l.level}</td>
                  <th scope="row" className="hatch-readiness-scale__name">
                    {l.name}
                  </th>
                  <td className="hatch-readiness-scale__stage">
                    <span className={`hatch-readiness-scale__swatch hatch-readiness-scale__swatch--${stageClass(l.stage)}`} />
                    {l.stageName ?? l.stage}
                  </td>
                  <td className="hatch-readiness-scale__meaning">{l.meaning}</td>
                  <td className="hatch-readiness-scale__proof">{l.proof}</td>
                  <td className="hatch-readiness-scale__count">{count(l.level)}</td>
                </tr>
              ))}
          </tbody>
        </table>

        {zero && (
          <p className="hatch-readiness-scale__zero">
            <strong>{label} 0, {zero.name}.</strong> Nothing holds yet, in the {zero.stageName ?? zero.stage} stage.{' '}
            <span className="hatch-readiness-scale__zero-count">
              {counts[0] === 1 ? '1 area stands here' : `${counts[0]} areas stand here`}.
            </span>
          </p>
        )}
      </details>
    </section>
  );
}

/** The scale on paper, laid open and read down the page: each stage with its range and its line, then the nine levels
    with their number, name, stage, meaning and proof. Nothing here is a control. It must not carry the on-screen
    scale's class, which the Readiness page's own printing hides. With `own`, it is one project's own levels: no proof
    line where the meaning is the project's, and no house summary under a stage the project has renamed. */
function PaperScale({
  levels,
  stages,
  own,
}: {
  levels: ScaleLevel[];
  stages: ReadinessStage[];
  own?: { name: string; ladder: ReadinessLadder };
}) {
  return (
    <section className="hatch-readiness-about hatch-readiness-about--paper" aria-labelledby="about-trl-heading">
      <h2 id="about-trl-heading" className="hatch-readiness-about__heading">
        {own ? <>About {own.name}&rsquo;s levels</> : 'About TRL'}
      </h2>
      <p className="hatch-readiness-about__lead">
        {own ? (
          <>
            These are {own.name}&rsquo;s own levels, 1 to 9. {renamesWords(own.ladder)} An area stands at a level when
            every capability written at or below it holds.
          </>
        ) : (
          <>
            Technology Readiness Level is NASA&rsquo;s nine-step maturity scale, from an idea on paper (1) to proven in
            operation (9). An area stands at a level when every capability written at or below it holds.
          </>
        )}
      </p>

      <h3 className="hatch-readiness-about__subheading">The four stages</h3>
      <ul className="hatch-readiness-about__stages">
        {stages.map((s) => (
          <li key={s.from} className="hatch-readiness-about__stage">
            <strong>{s.name}</strong> {rangeWords(s)}.{s.summary !== '' && ` ${s.summary}`}
          </li>
        ))}
      </ul>

      <h3 className="hatch-readiness-about__subheading">The nine levels</h3>
      <ol className="hatch-readiness-about__levels">
        {levels
          .filter((l) => l.level > 0)
          .map((l) => (
            <li key={l.level} className="hatch-readiness-about__level">
              <h4 className="hatch-readiness-about__level-name">
                {l.level} {l.name} <span className="hatch-readiness-about__level-stage">{l.stageName ?? l.stage}</span>
              </h4>
              <p className="hatch-readiness-about__meaning">{l.meaning}</p>
              {l.proof !== '' && (
                <p className="hatch-readiness-about__proof">
                  <strong>What proves it:</strong> {l.proof}
                </p>
              )}
            </li>
          ))}
      </ol>
    </section>
  );
}

/** `1 to 3`, `4 and 5` or `6`: the levels a stage covers, as the stage line writes them. */
function rangeWords({ from, to }: ReadinessStage): string {
  if (from === to) return String(from);
  return to === from + 1 ? `${from} and ${to}` : `${from} to ${to}`;
}
