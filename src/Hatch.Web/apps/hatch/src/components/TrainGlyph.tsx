/** The train, drawn the way the other board controls are: one colour, a 24 by 24 box, 2 pixel strokes, no fill.
    The two lamps are dots, a stroke wider than the rest. */
export function TrainGlyph({ className }: { className?: string }) {
  return (
    <svg className={className} viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <rect x="5" y="3" width="14" height="14" rx="3" />
      <path d="M5 11h14" />
      <path className="hatch-trains-glyph-lamps" d="M8.5 14h.01M15.5 14h.01" />
      <path d="M8 17l-2 4M16 17l2 4" />
    </svg>
  );
}
