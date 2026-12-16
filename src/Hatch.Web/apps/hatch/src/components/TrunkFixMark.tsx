import { hasTrunkFix, trunkFixTitle } from '../lib/trunkFix';
import type { TrunkFix } from '../types';

/**
 * The wrench worn by an issue a failing trunk names as its fix. One component
 * for the board card, the peek and the issue page's header, so the three agree.
 * Inline, so it sits inside a paragraph as well as a row of marks.
 */
export function TrunkFixMark({ fixes }: { fixes: TrunkFix[] | null | undefined }) {
  if (!hasTrunkFix(fixes)) return null;
  const title = trunkFixTitle(fixes);
  return (
    <span className="hatch-card-trunkfix" title={title} role="img" aria-label={title}>
      <svg viewBox="0 0 24 24" width="12" height="12" aria-hidden="true" focusable="false">
        <path
          d="M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.77-3.77a6 6 0 0 1-7.94 7.94l-6.91 6.91a2.12 2.12 0 0 1-3-3l6.91-6.91a6 6 0 0 1 7.94-7.94l-3.76 3.76z"
          fill="none"
          stroke="currentColor"
          strokeWidth="2.2"
          strokeLinejoin="round"
          strokeLinecap="round"
        />
      </svg>
    </span>
  );
}
