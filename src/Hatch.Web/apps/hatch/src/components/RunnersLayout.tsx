import { useCallback, useState } from 'react';
import { Outlet, useMatch, useNavigate, useOutletContext } from 'react-router-dom';
import { Button, EmptyState, PageHeader } from '@hatch/ui';
import { CreateRunnerDialog } from './CreateRunnerDialog';
import { LocalModelsCard } from './LocalModelsCard';
import { RunnerList } from './RunnerList';
import { getStaiff, getStatuses } from '../api/client';
import { useLoaded } from '../lib/useLoaded';
import { useRunner, useRunners } from '../lib/useRunners';
import { useMe } from '../lib/useMe';
import { canCreateRunner } from '../lib/runnerKey';
import { useAttentionContext } from '../lib/useAttentionContext';
import { waitingOnARunnerLines } from '../lib/attention';
import { usePhone } from '../lib/viewport';
import type { RunnerSecret } from '../lib/runnerKey';
import type { Part, Runner, Status } from '../types';

export type { RunnerSecret } from '../lib/runnerKey';

/** What the layout hands its detail route through the `<Outlet/>` context. */
export interface RunnersOutlet {
  runners: Runner[] | null;
  /** The picked runner as its own read answered it, every session included -
      null with none picked, until that read lands, and after a failed first
      read. The list's runners carry live sessions alone. */
  picked: Runner | null;
  /** The board's columns, for the settings card's column list. Null until read, and after a failed read. */
  statuses: Status[] | null;
  /** The board's part, for the line that says whether its runner takes passes. Null until read, and after a failed or refused read. */
  part: Part | null;
  secret: RunnerSecret | null;
  setSecret: (secret: RunnerSecret | null) => void;
  /** Ask both reads again now - a save asks, so the card draws what is true. */
  reload: () => Promise<void>;
}

export const useRunnersOutlet = () => useOutletContext<RunnersOutlet>();

/** The right pane's `index` route: nothing is picked yet. */
export function RunnersIndex() {
  return <EmptyState message="Pick a runner to see its sessions and settings." />;
}

/**
 * The master-detail shell at `/runners`: one `useRunners` poll shared by the
 * list and the detail, and one `useRunner` poll for the picked runner's own
 * sessions, a grid on the desk and two pages on the phone - see
 * docs/runners-page-design.md, "Routes and layout".
 */
export function RunnersLayout() {
  const match = useMatch('/runners/:name');
  const selected = match?.params.name;
  const { runners, error: listError, reload: reloadList } = useRunners(true, true);
  const { runner: picked, error: pickedError, reload: reloadPicked } = useRunner(selected);
  const error = listError ?? pickedError;
  // Both, together: a press on the detail changes the list's row and the picked runner's sessions.
  const reload = useCallback(async () => {
    await Promise.all([reloadList(), reloadPicked()]);
  }, [reloadList, reloadPicked]);
  const { data: statuses } = useLoaded(getStatuses);
  // Read once: who the part's runner is changes rarely. A person who cannot see the part gets a 404, which draws nothing.
  const { data: part } = useLoaded(getStaiff);
  const { me, isAdmin } = useMe();
  const { attention } = useAttentionContext();
  const canCreate = canCreateRunner(me);
  const wallOff = me?.kind === 'local' || me?.kind === 'none';
  const now = new Date();
  const phone = usePhone();
  const navigate = useNavigate();
  const [secret, setSecret] = useState<RunnerSecret | null>(null);
  const [creating, setCreating] = useState(false);
  const outlet = { runners, picked, statuses, part, secret, setSecret, reload };

  function onCreated(created: RunnerSecret) {
    setCreating(false);
    setSecret(created);
    navigate(`/runners/${encodeURIComponent(created.name)}`);
    void reload();
  }

  const list = (
    <>
      <RunnerList
        runners={runners}
        selected={selected}
        canCreate={canCreate}
        wallOff={wallOff}
        now={now}
        onCreate={() => setCreating(true)}
        statuses={statuses}
      />
      <LocalModelsCard />
    </>
  );
  // Never on the wall-off variant: the routes this opens are dormant there,
  // and hatch config bootstraps the runner instead.
  const headerActions = canCreate && (
    <Button variant="primary" onClick={() => setCreating(true)}>
      Create runner
    </Button>
  );
  const header = <PageHeader title="Runners" actions={headerActions} />;
  const failed = error && <p className="text-danger">{error}</p>;
  // A project no live runner meets the declaration of stays folded from every runner: the board holds it
  // rather than lifting it, so this is where somebody who can fix the file is told.
  const waiting = attention?.waitingOnARunner ?? [];
  const held = waiting.length > 0 && (
    <div className="hatch-runner-note" role="alert">
      {waitingOnARunnerLines(waiting).map((line) => (
        <p key={line}>{line}</p>
      ))}
    </div>
  );
  const dialog = (
    <CreateRunnerDialog
      open={creating}
      onClose={() => setCreating(false)}
      onCreated={onCreated}
      chooseOwner={isAdmin}
    />
  );

  if (phone) {
    if (match) {
      return (
        <div className="hatch-page">
          <Outlet context={outlet} />
        </div>
      );
    }

    return (
      <div className="hatch-page">
        {header}
        {failed}
        {held}
        {list}
        {dialog}
      </div>
    );
  }

  return (
    <div className="hatch-page hatch-page--split">
      {header}
      {failed}
      {held}
      <div className="hatch-runners-split">
        <section className="hatch-runners-pane">{list}</section>
        <section className="hatch-runners-pane">
          <Outlet context={outlet} />
        </section>
      </div>
      {dialog}
    </div>
  );
}
