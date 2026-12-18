import { STAGES } from '../lib/trl';
import { levelOf } from '../lib/readiness';
import type { ReadinessLevel, ReadinessStage } from '../types';

const stageClass = (word: string): string => STAGES.find((s) => s.word === word)?.id ?? 'concept';

/** The scale, opened in place: the four stages, then the nine levels with their stage, meaning, proof and the count
    of areas standing at each. Level 0 is a line below. A `<details>`, so it holds no state of its own. */
export function ReadinessScale({
  levels,
  stages,
  counts,
}: {
  levels: ReadinessLevel[];
  stages: ReadinessStage[];
  /** Areas at each level, 0 to 9. */
  counts: number[];
}) {
  const zero = levelOf(levels, 0);
  const count = (n: number) => (counts[n] > 0 ? counts[n] : '–');

  return (
    <section className="hatch-readiness-about" aria-labelledby="about-trl-heading">
      <p className="hatch-readiness-about__lead">
        <strong id="about-trl-heading">About TRL.</strong> Technology Readiness Level is NASA&rsquo;s nine-step maturity
        scale, from an idea on paper (1) to proven in operation (9). An area stands at a level when every capability
        written at or below it holds. Stages: {stages.map((s) => `${s.name} ${rangeWords(s)}`).join(' · ')}.
      </p>

      <details id="about-trl" className="hatch-readiness-scale">
        <summary className="hatch-readiness-scale__toggle">
          <span className="hatch-readiness-scale__show">Show the scale</span>
          <span className="hatch-readiness-scale__hide">Hide the scale</span>
        </summary>

        <table className="hatch-readiness-scale__table">
          <thead>
            <tr>
              <th scope="col">TRL</th>
              <th scope="col">Name</th>
              <th scope="col">Stage</th>
              <th scope="col">What it means for software</th>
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
                    {l.stage}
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
            <strong>TRL 0, {zero.name}.</strong> Nothing holds yet, in the {zero.stage} stage.{' '}
            <span className="hatch-readiness-scale__zero-count">
              {counts[0] === 1 ? '1 area stands here' : `${counts[0]} areas stand here`}.
            </span>
          </p>
        )}
      </details>
    </section>
  );
}

/** `1 to 3`, `4 and 5` or `6`: the levels a stage covers, as the stage line writes them. */
function rangeWords({ from, to }: ReadinessStage): string {
  if (from === to) return String(from);
  return to === from + 1 ? `${from} and ${to}` : `${from} to ${to}`;
}
