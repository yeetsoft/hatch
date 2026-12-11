/** The one line over the app that says nothing here is real. */
export function DemoBanner({ home }: { home: string }) {
  return (
    <div className="demo-banner" role="note">
      <span>This is a demo. Nothing you do here is saved.</span>
      <a href={home}>Back to the Hatch site</a>
    </div>
  );
}
