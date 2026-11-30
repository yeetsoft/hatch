import { SegmentedControl } from '@hatch/ui';
import type { AmbitionsMode } from '../lib/ambitionReport';

const PARTS: readonly { value: AmbitionsMode; label: string }[] = [
  { value: 'steer', label: 'Steer' },
  { value: 'report', label: 'Report' },
];

/** The two-part switch beside the Ambitions title: Steer | Report. */
export function AmbitionViewSwitch({ mode, onView }: { mode: AmbitionsMode; onView: (mode: AmbitionsMode) => void }) {
  return <SegmentedControl label="View" options={PARTS} value={mode} onSelect={onView} />;
}
