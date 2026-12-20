import { Menu } from '@hatch/ui';
import { attentionDotTone, attentionLabel, attentionTone } from '../lib/attention';
import { useAttentionContext } from '../lib/useAttentionContext';
import { useBarFold } from '../lib/useBarFold';
import { useUtilizationContext } from '../lib/useUtilizationContext';
import { batteryLabel, hasBattery, percentLabel, rowPercent, sessionLimit, usageVars, worstRow } from '../lib/utilization';
import { BatteryGlyph } from './UtilizationBattery';
import { Robot } from './Robot';

/**
 * The battery and the attention control, as the first rows of the gear's panel,
 * for the widths where the bar has no room for them (lib/viewport.ts).
 *
 * Each row appears only while its control is folded out of the bar, and the
 * usage row only while a battery reports. They open what the bar still holds,
 * always mounted: the usage dialog and the attention panel are not portalled,
 * and the gear's panel is hidden, so neither can live in it. Pressing a row
 * closes the gear's panel (`Menu.Item` does) and sets the shared state
 * (lib/useBarFold.ts).
 *
 * Returns null when neither row is drawn, so no divider is left over.
 */
export function GearBarRows() {
  const { attention } = useAttentionContext();
  const { reading, now } = useUtilizationContext();
  const { batteryFolded, robotFolded, setUsageOpen, setAttentionOpen } = useBarFold();

  const showUsage = batteryFolded && hasBattery(reading);
  if (!showUsage && !robotFolded) return null;

  const tone = attentionTone(attention);
  const dotTone = attentionDotTone(attention);
  const worst = worstRow(reading, now);
  const label = batteryLabel(reading, now);

  return (
    <>
      {robotFolded && (
        <Menu.Item
          as="button"
          type="button"
          className="hatch-gear-attention"
          aria-haspopup="true"
          onClick={() => setAttentionOpen(true)}
        >
          <span className="hatch-attention-glyph-wrap">
            <Robot lit={tone === 'asking'} className="hatch-attention-glyph" />
            {dotTone !== null && (
              <span className={`hatch-attention-dot hatch-attention-dot-${dotTone}`} aria-hidden="true" />
            )}
          </span>
          <span>{attentionLabel(attention)}</span>
        </Menu.Item>
      )}
      {showUsage && (
        <Menu.Item
          as="button"
          type="button"
          className="hatch-gear-usage"
          aria-label={label}
          aria-haspopup="dialog"
          onClick={() => setUsageOpen(true)}
        >
          <span className="hatch-gear-usage-square" style={usageVars(worst ? rowPercent(worst, now) : 0)}>
            <BatteryGlyph reading={reading} now={now} />
          </span>
          <span>{percentLabel(sessionLimit(reading), now)}</span>
        </Menu.Item>
      )}
      <hr className="hatch-menu__divider" />
    </>
  );
}
