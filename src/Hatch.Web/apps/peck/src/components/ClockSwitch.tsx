import { useState } from 'react';
import { keep } from '../keep';
import { useClockOn } from '../lib/useClockOn';

/**
 * The switch in Focus's menu that keeps or drops the person's clock on every
 * device they use. On is the default. It reads and writes through `keep`, so it
 * works with no signal: the change waits in the queue like any other.
 *
 * What the person just chose shows at once, while the phone saves it, so the
 * switch never snaps back for the moment the save takes. It gives way to the
 * stored value as soon as that differs from the one the choice was made against.
 */
export function ClockSwitch() {
  const on = useClockOn();
  const [asked, setAsked] = useState<{ was: boolean | undefined; on: boolean } | null>(null);
  const shown = asked !== null && asked.was === on ? asked.on : on === true;

  return (
    <div className="peck-focus-clock-switch">
      <label className="peck-focus-look">
        <input
          type="checkbox"
          role="switch"
          checked={shown}
          disabled={on === undefined}
          onChange={(event) => {
            const chosen = event.target.checked;
            setAsked({ was: on, on: chosen });
            keep.setClock(chosen).catch(() => setAsked(null));
          }}
        />
        <span>Keep time on my todos</span>
      </label>
      <p className="peck-muted">Off: focus keeps no time on any device. Time already kept stays.</p>
    </div>
  );
}
