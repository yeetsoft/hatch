import { CapabilityDot } from '../../components/CapabilityDot';
import { TrlBand } from '../../components/TrlBand';
import { TrlBar } from '../../components/TrlBar';
import { TrlDot } from '../../components/TrlDot';
import { LOOKS, LOOK_WORDS, STAGES, barLabel } from '../../lib/trl';
import type { BarGoal, LookCounts } from '../../lib/trl';
import { GalleryPage, GallerySection } from '../components/Gallery';
import { Swatch } from '../components/Swatch';
import { useTokenValues } from '../lib/useTokenValues';

const TOKENS = [...STAGES.flatMap((stage) => [`--trl-${stage.id}`, `--trl-${stage.id}-ink`]), '--trl-empty'];

/** How many areas each band is shown with. */
const BAND_COUNTS = { concept: 3, prototype: 4, beta: 2, live: 2 };

/** A bar at each stage, and one with nothing holding. */
const BARS: { level: number; counts: LookCounts; goal?: BarGoal }[] = [
  { level: 2, counts: { delivered: 2, 'not-started': 1 } },
  { level: 5, counts: { delivered: 4, 'in-progress': 1, 'not-started': 2 } },
  { level: 6, counts: { delivered: 5, stopped: 1 } },
  { level: 8, counts: { delivered: 7, waiting: 1 } },
  { level: 0, counts: { 'not-started': 3 } },
  /* A goal still ahead, one whose day has gone by, and one reached. */
  { level: 5, counts: { delivered: 4, 'in-progress': 1, 'not-started': 2 }, goal: { level: 7, by: '2027-06-30', met: false, pastDate: false } },
  { level: 4, counts: { delivered: 3, 'not-started': 2 }, goal: { level: 6, by: '2026-12-15', met: false, pastDate: true } },
  { level: 7, counts: { delivered: 6, 'not-started': 1 }, goal: { level: 7, by: '2027-03-31', met: true, pastDate: false } },
];

export function TrlPage() {
  const values = useTokenValues(TOKENS);

  return (
    <GalleryPage
      title="TRL chart"
      blurb="The parts the Readiness page is drawn with. A Technology Readiness Level (TRL) runs from 1 to 9, in four stages."
    >
      <GallerySection
        title="Stage colours"
        note="One blue at four depths: a higher level stands out more on either ground. The fill paints a bar and a band; its -ink writes the stage's word, and reads at 4.5:1 on the card."
      >
        <div className="design-swatch-grid">
          {STAGES.flatMap((stage) => [
            <Swatch
              key={stage.id}
              token={`--trl-${stage.id}`}
              value={values[`--trl-${stage.id}`]}
              use={`${stage.word}, ${stage.range}`}
            />,
            <Swatch
              key={`${stage.id}-ink`}
              token={`--trl-${stage.id}-ink`}
              value={values[`--trl-${stage.id}-ink`]}
              use={`${stage.word} in words`}
            />,
          ])}
          <Swatch token="--trl-empty" value={values['--trl-empty']} use="A cell not reached" />
        </div>
      </GallerySection>

      <GallerySection title="Bands" note="One tile a stage: how many areas stand in it, its word and its levels.">
        <div className="design-trl-sheet design-trl-bands">
          {STAGES.map((stage) => (
            <TrlBand key={stage.id} stage={stage} count={BAND_COUNTS[stage.id]} />
          ))}
        </div>
      </GallerySection>

      <GallerySection
        title="Bar"
        note="Filled up to the level, all in the colour of the stage reached. A goal hatches the cells between the level and itself and marks its own cell's right edge: in ink while ahead, in warning once its day has gone by, in success once met. It is one image to a screen reader; the words under each bar are its label."
      >
        <div className="design-trl-sheet design-trl-bars">
          {BARS.map((bar) => (
            <div key={bar.level}>
              <TrlBar {...bar} />
              <p className="design-gallery-note">{barLabel(bar)}</p>
            </div>
          ))}
        </div>
      </GallerySection>

      <GallerySection
        title="Dots"
        note="Five looks, each a shape as well as a colour. A red ring is Stopped holding and nothing else. The small dot sits in a bar's cell; the numbered one carries the level."
      >
        <div className="design-trl-sheet design-trl-dots">
          {LOOKS.map((look, index) => (
            <div key={look} className="design-trl-dot-cell">
              <TrlDot look={look} />
              <CapabilityDot state={look} number={index + 3} />
              <span>{LOOK_WORDS[look]}</span>
            </div>
          ))}
        </div>
      </GallerySection>
    </GalleryPage>
  );
}
