import { ASSISTANT_MARK_SHARDS, ASSISTANT_MARK_SPARK, ASSISTANT_MARK_VIEWBOX } from '../brand/assistantMark';

export interface AssistantMarkProps {
  /** Width and height. 20 is the bar's, the Search glass's size. */
  size?: number;
  className?: string;
}

/**
 * The Assistant mark - the shell broken open round a spark - drawn in
 * currentColor so it takes the ink of wherever it sits: --on-chrome on the
 * bar, --ink on a page. It is decoration: aria-hidden, with the control that
 * holds it naming it. The geometry is ../brand/assistantMark.ts's; this draws
 * it and nothing else.
 */
export function AssistantMark({ size = 20, className }: AssistantMarkProps) {
  return (
    <svg
      className={className}
      width={size}
      height={size}
      viewBox={ASSISTANT_MARK_VIEWBOX}
      fill="currentColor"
      aria-hidden="true"
      focusable="false"
    >
      {ASSISTANT_MARK_SHARDS.map((d) => (
        <path key={d} d={d} />
      ))}
      <path d={ASSISTANT_MARK_SPARK} />
    </svg>
  );
}
