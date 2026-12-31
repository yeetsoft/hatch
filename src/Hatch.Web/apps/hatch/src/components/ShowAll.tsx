/**
 * What a column says when a limited read left cards out of it: that a filter
 * may match some of them, if one is on, and the press that loads them. A
 * filter only sees the cards that are loaded, so without the sentence a short
 * result over a Done column would read as the whole answer.
 */
export function ShowAll({
  unloaded,
  total,
  filtering,
  onShowAll,
}: {
  unloaded: number;
  total: number;
  filtering: boolean;
  onShowAll?: () => void;
}) {
  if (unloaded <= 0 || !onShowAll) return null;

  return (
    <>
      {filtering && (
        <p className="hatch-column-hidden">The filter may match some of the {unloaded} cards not loaded.</p>
      )}
      <button type="button" className="hatch-column-fold hatch-column-showall" onClick={onShowAll}>
        Show all {total}
      </button>
    </>
  );
}
