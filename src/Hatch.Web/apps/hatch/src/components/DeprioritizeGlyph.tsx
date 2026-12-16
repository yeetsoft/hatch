import { useId } from 'react';
import type { GlyphState } from '../lib/projectLevel';

const SHAPE = '12,21 19,13 15,13 15,4 9,4 9,13 5,13';

/**
 * The down arrow a scope row's owner presses to make a project low priority:
 * the up arrow's shape, turned over. Outlined at rest, solid at its own level
 * (`filled`), and half-filled on the left while hovered or focused (`half`) -
 * a second copy of the same shape, clipped to the left half, laid over the
 * outline. `currentColor`, so App.css's `--level-deprioritize` on the button
 * is what colours it.
 */
export function DeprioritizeGlyph({ state }: { state: GlyphState }) {
  const clipId = useId();
  return (
    <svg
      viewBox="0 0 24 24"
      width={16}
      height={16}
      stroke="currentColor"
      strokeWidth={2}
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      <polygon points={SHAPE} fill={state === 'filled' ? 'currentColor' : 'none'} />
      {state === 'half' && (
        <>
          <clipPath id={clipId}>
            <rect x={0} y={0} width={12} height={24} />
          </clipPath>
          <polygon points={SHAPE} fill="currentColor" stroke="none" clipPath={`url(#${clipId})`} />
        </>
      )}
    </svg>
  );
}
