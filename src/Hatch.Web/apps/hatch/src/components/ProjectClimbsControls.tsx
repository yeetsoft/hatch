/**
 * The project dialog's Climbs part: how many of a board's areas climb at once.
 * An owner types it, and the dialog's own Save writes it; anyone else reads one
 * sentence.
 */
export function ProjectClimbsControls({
  value,
  saved,
  canEdit,
  noLadder,
  error,
  onChange,
}: {
  /** The box's text. */
  value: string;
  /** What the project holds, which is what a reader who may not edit is told. */
  saved: number;
  canEdit: boolean;
  /** The ladder has been read and there is none, so nothing climbs. */
  noLadder: boolean;
  /** The server's sentence for a refused number. */
  error: string | null;
  onChange: (value: string) => void;
}) {
  return (
    <>
      {canEdit ? (
        <>
          <label>
            Areas climbing at once{' '}
            <input
              type="number"
              inputMode="numeric"
              min={1}
              max={100}
              value={value}
              onChange={(e) => onChange(e.target.value)}
            />
          </label>
          {error && <p className="text-danger">{error}</p>}
        </>
      ) : (
        <p>
          Up to {saved} {saved === 1 ? 'area climbs' : 'areas climb'} at once.
        </p>
      )}
      {noLadder && <p className="hatch-section-hint text-muted">Climbs need a ladder.</p>}
    </>
  );
}
