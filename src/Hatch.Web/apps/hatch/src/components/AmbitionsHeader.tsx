import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { PageHeader } from '@hatch/ui';
import { AmbitionViewSwitch } from './AmbitionViewSwitch';
import type { AmbitionsMode } from '../lib/ambitionReport';

/** The Ambitions page's heading, the same over both its modes: the title, the
    switch beside it, what the page is for and the mode's own actions. */
export function AmbitionsHeader({
  mode,
  onView,
  actions,
}: {
  mode: AmbitionsMode;
  /** Changes the mode; left off, no switch is drawn. */
  onView?: (mode: AmbitionsMode) => void;
  actions?: ReactNode;
}) {
  return (
    <PageHeader
      title="Ambitions"
      switcher={onView && <AmbitionViewSwitch mode={mode} onView={onView} />}
      description={
        <>
          What you are driving at, across every project, each checked against the trunk on every pass.{' '}
          <Link to="/docs/ambitions" className="hatch-ambition-docs-link">
            How ambitions work
          </Link>
        </>
      }
      actions={actions}
    />
  );
}
