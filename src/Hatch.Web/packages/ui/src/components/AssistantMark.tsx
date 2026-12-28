import { ASSISTANT_MARK_SHARDS, ASSISTANT_MARK_SPARK, ASSISTANT_MARK_VIEWBOX } from '../brand/assistantMark';

export interface AssistantMarkProps {
  /** Width and height. 20 is the bar's, the Search glass's size. */
  size?: number;
  className?: string;
  /**
   * `ink` (the default) draws every piece in currentColor. `bar` keeps that
   * fill and adds classes, so App.css can colour the yolk and the three shell
   * pieces (--assistant-yolk, --assistant-shell-1 to -3) for the board's bar;
   * under forced colours the same stylesheet gives the pieces back to
   * currentColor.
   */
  paint?: 'ink' | 'bar';
}

/**
 * The Assistant mark - the shell broken open round a spark - drawn in
 * currentColor so it takes the ink of wherever it sits: --on-chrome on the
 * bar, --ink on a page. With `paint="bar"` the pieces carry classes
 * (assistant-mark--bar on the svg; assistant-mark__shell--1 to --3 and
 * assistant-mark__yolk on the paths) so the bar can paint them in colour. It
 * is decoration: aria-hidden, with the control that holds it naming it. The
 * geometry is ../brand/assistantMark.ts's; this draws it and nothing else.
 */
export function AssistantMark({ size = 20, className, paint = 'ink' }: AssistantMarkProps) {
  const bar = paint === 'bar';
  const classes = [bar ? 'assistant-mark--bar' : '', className ?? ''].filter(Boolean).join(' ') || undefined;
  return (
    <svg
      className={classes}
      width={size}
      height={size}
      viewBox={ASSISTANT_MARK_VIEWBOX}
      fill="currentColor"
      aria-hidden="true"
      focusable="false"
    >
      {ASSISTANT_MARK_SHARDS.map((d, at) => (
        <path key={d} d={d} className={bar ? `assistant-mark__shell--${at + 1}` : undefined} />
      ))}
      <path d={ASSISTANT_MARK_SPARK} className={bar ? 'assistant-mark__yolk' : undefined} />
    </svg>
  );
}
