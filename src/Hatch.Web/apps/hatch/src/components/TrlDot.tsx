import { LOOK_CLASS, LOOK_WORDS } from '../lib/trl';
import type { DotLook } from '../lib/trl';

/** One capability's small dot, as a bar's cell holds it. Its ring and fill tell
    the five looks apart, and its name says which it is. */
export function TrlDot({ look }: { look: DotLook }) {
  return <span className={`hatch-trl-dot hatch-trl-dot--${LOOK_CLASS[look]}`} role="img" aria-label={LOOK_WORDS[look]} />;
}
