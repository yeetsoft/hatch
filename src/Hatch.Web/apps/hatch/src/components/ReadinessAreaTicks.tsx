import type { ReadinessProject } from '../types';

/**
 * One project's areas as tick boxes, in the page's order, an area under another indented beneath it. Shared by the
 * Download PDF dialog and a room's readiness schedule, which tick areas by the same rules (`lib/readinessAreaTicks`).
 * The class names are the dialog's own: its tests and styles name them.
 */
export function ReadinessAreaTicks({
  project,
  ticked,
  legend,
  disabled = false,
  onTick,
}: {
  project: ReadinessProject;
  ticked: ReadonlySet<number>;
  /** What the fieldset is called: "Areas", or "Areas in Spotlite" where a card draws several. */
  legend: string;
  disabled?: boolean;
  onTick: (id: number, on: boolean) => void;
}) {
  return (
    <fieldset className="hatch-readiness-download__areas" disabled={disabled}>
      <legend>{legend}</legend>
      {project.areas.length === 0 ? (
        <p className="text-muted">This project has no area yet.</p>
      ) : (
        project.areas.map((area) => (
          <label
            key={area.id}
            className={
              area.parentId === null
                ? 'hatch-readiness-download__area'
                : 'hatch-readiness-download__area hatch-readiness-download__area--under'
            }
          >
            <input type="checkbox" checked={ticked.has(area.id)} onChange={(e) => onTick(area.id, e.target.checked)} />
            {area.name}
          </label>
        ))
      )}
    </fieldset>
  );
}
