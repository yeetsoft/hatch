import { useRef } from 'react';
import { Menu, MenuCaret } from '@hatch/ui';
import { SINCE_VISIT_LABEL } from '../lib/readinessSince';
import type { SinceChoice } from '../lib/readinessSince';

const PRESETS: { words: string; choice: SinceChoice }[] = [
  { words: SINCE_VISIT_LABEL, choice: { kind: 'visit' } },
  { words: 'The last 7 days', choice: { kind: 'days', days: 7 } },
  { words: 'The last 30 days', choice: { kind: 'days', days: 30 } },
];

const same = (a: SinceChoice, b: SinceChoice) =>
  a.kind === b.kind && (a.kind !== 'days' || (b.kind === 'days' && a.days === b.days));

/** A date box reports a year as it is typed, `0002` then `0020`, so a day before this is not yet a choice. */
const EARLIEST_DAY = '2000-01-01';

/** The header's "Since 7 Dec" press: what the page reads from. It opens on a press alone, since a passing pointer must
    not open a panel with a field in it. */
export function ReadinessSince({
  label,
  choice,
  today,
  onChoose,
}: {
  /** The press's words, from the instant the drawn read ran from. */
  label: string;
  choice: SinceChoice;
  /** The reader's day, `YYYY-MM-DD`: the last one that may be chosen. */
  today: string;
  onChoose: (choice: SinceChoice) => void;
}) {
  const dateRef = useRef<HTMLInputElement>(null);

  return (
    <Menu
      label={label}
      hover={false}
      align="end"
      trigger={(props) => (
        <button {...props} className="hatch-btn hatch-btn--secondary hatch-readiness-since">
          {label} <MenuCaret />
        </button>
      )}
    >
      {PRESETS.map((preset) => (
        <Menu.Item
          key={preset.words}
          as="button"
          type="button"
          className="hatch-readiness-since-item"
          aria-current={same(preset.choice, choice) ? 'true' : undefined}
          onClick={() => {
            if (dateRef.current) dateRef.current.value = '';
            onChoose(preset.choice);
          }}
        >
          {preset.words}
        </Menu.Item>
      ))}
      <label className="hatch-menu__row hatch-readiness-since-date">
        <span className="hatch-menu__row-label">Since a date</span>
        <input
          ref={dateRef}
          type="date"
          max={today}
          defaultValue={choice.kind === 'date' ? choice.day : ''}
          onChange={(e) => {
            const day = e.target.value;
            if (day >= EARLIEST_DAY) onChoose({ kind: 'date', day });
          }}
        />
      </label>
    </Menu>
  );
}
