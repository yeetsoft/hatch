/* The bar over the Steer list: search, the narrowings, the order and the views. It only writes a view; the address
   holds it, and lib/steerView and lib/steerViews say what can be wrong. */

import { useEffect, useRef, useState } from 'react';
import { Button, Field, Menu, MenuCaret, Modal } from '@hatch/ui';
import { addReadinessView, putReadinessViewOpens, removeReadinessView, renameReadinessView } from '../api/client';
import { Facet } from './Facet';
import { message } from '../lib/errors';
import { facetClass } from '../lib/facet';
import { FILTERS, ORDERS, toggleFilter, viewQuery, viewWords } from '../lib/steerView';
import type { SteerView } from '../lib/steerView';
import { BUILT_IN_VIEWS, MOST_VIEW_NAME, builtKey, matchingView, nameProblem, resolveOpening, savedKey } from '../lib/steerViews';
import type { MatchedView } from '../lib/steerViews';
import type { SavedReadinessView, SavedReadinessViews } from '../types';

/** How long after the last key the search is written. */
const SEARCH_WAIT = 250;

export function SteerBar({
  view,
  names,
  saved,
  onView,
  onSaved,
}: {
  view: SteerView;
  /** The number names seen, for Use. */
  names: string[];
  /** The person's views, or null where the caller keeps none or they are not read: then only the built-ins show. */
  saved: SavedReadinessViews | null;
  onView: (view: SteerView) => void;
  onSaved: (fresh: SavedReadinessViews) => void;
}) {
  const uses = view.used && !names.some((n) => n.toLowerCase() === view.used.toLowerCase()) ? [view.used, ...names] : names;
  const used = uses.find((n) => n.toLowerCase() === view.used.toLowerCase()) ?? view.used;

  return (
    <div className="hatch-steer-bar">
      <SearchBox view={view} onView={onView} />
      <div className="hatch-steer-bar__filters" role="group" aria-label="Narrow to">
        {FILTERS.map((filter) => {
          const on = view.filters.includes(filter.value);
          return (
            <button
              key={filter.value}
              type="button"
              className={facetClass(on)}
              aria-pressed={on}
              onClick={() => onView(toggleFilter(view, filter.value))}
            >
              {filter.label}
            </button>
          );
        })}
      </div>
      {view.used && (
        <Facet
          label="Use"
          lit
          value={used}
          options={uses.map((n) => ({ value: n, text: n }))}
          onChange={(next) => onView({ ...view, used: next })}
        />
      )}
      {/* One box, so a wrap never parts the button from the order it reverses. */}
      <div className="hatch-steer-bar__sort">
        <Facet
          label="Sort"
          lit={view.order !== 'name'}
          value={view.order}
          options={ORDERS.map((o) => ({ value: o.value, text: o.label }))}
          onChange={(next) => onView({ ...view, order: ORDERS.find((o) => o.value === next)?.value ?? 'name' })}
        />
        <button
          type="button"
          className={`${facetClass(view.desc)} hatch-steer-bar__direction`}
          aria-label="Descending"
          aria-pressed={view.desc}
          title={view.desc ? 'Descending' : 'Ascending'}
          onClick={() => onView({ ...view, desc: !view.desc })}
        >
          <span aria-hidden="true">{view.desc ? '↓' : '↑'}</span>
        </button>
      </div>
      <ViewPicker view={view} saved={saved} onView={onView} onSaved={onSaved} />
    </div>
  );
}

/** The box writes a moment after the last key, at once on Enter, and follows the address where something else
    changes it. */
function SearchBox({ view, onView }: { view: SteerView; onView: (view: SteerView) => void }) {
  const [draft, setDraft] = useState(view.search);
  const [followed, setFollowed] = useState(view.search);
  if (view.search !== followed) {
    setFollowed(view.search);
    if (view.search !== draft.trim()) setDraft(view.search);
  }

  /* The newest view, so a press made while a key waits is not undone by it. */
  const latest = useRef({ view, onView });
  useEffect(() => {
    latest.current = { view, onView };
  });
  const timer = useRef<number | undefined>(undefined);
  /* A search changed from outside, such as by Clear, drops a key still waiting. */
  useEffect(() => () => window.clearTimeout(timer.current), [view.search]);

  const write = (search: string) => {
    window.clearTimeout(timer.current);
    latest.current.onView({ ...latest.current.view, search: search.trim() });
  };

  return (
    <input
      type="search"
      className="hatch-steer-bar__search"
      aria-label="Search areas"
      placeholder="Search areas"
      value={draft}
      onChange={(e) => {
        const next = e.target.value;
        setDraft(next);
        window.clearTimeout(timer.current);
        timer.current = window.setTimeout(() => write(next), SEARCH_WAIT);
      }}
      onKeyDown={(e) => {
        if (e.key === 'Enter') write(draft);
      }}
    />
  );
}

type Dialog = { kind: 'save' } | { kind: 'rename' | 'remove'; saved: SavedReadinessView };

function ViewPicker({
  view,
  saved,
  onView,
  onSaved,
}: {
  view: SteerView;
  saved: SavedReadinessViews | null;
  onView: (view: SteerView) => void;
  onSaved: (fresh: SavedReadinessViews) => void;
}) {
  const views = saved?.views ?? [];
  const matched: MatchedView | null = matchingView(view, views);
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [refusal, setRefusal] = useState<string | null>(null);
  const press = useRef<HTMLDivElement>(null);

  /* The row that opened a dialog is hidden once the menu shuts, so focus goes back to the press itself. */
  const close = () => {
    setDialog(null);
    window.setTimeout(() => press.current?.querySelector('button')?.focus());
  };

  const opens = async (open: string | null) => {
    setRefusal(null);
    try {
      onSaved(await putReadinessViewOpens(open));
    } catch (err) {
      setRefusal(message(err));
    }
  };

  const item = (key: string, name: string, pick: SteerView) => (
    <Menu.Item
      key={key}
      as="button"
      type="button"
      className="hatch-steer-bar__item"
      aria-current={matched?.key === key ? 'true' : undefined}
      onClick={() => onView(pick)}
    >
      <span>{name}</span>
      {saved?.opens === key && <span className="hatch-steer-bar__opens">opens here</span>}
    </Menu.Item>
  );

  const act = (words: string, onClick: () => void) => (
    <Menu.Item as="button" type="button" className="hatch-steer-bar__item" onClick={onClick}>
      {words}
    </Menu.Item>
  );

  return (
    <div className="hatch-steer-bar__views" ref={press}>
      <Menu
        label={matched ? `View: ${matched.name}` : 'Views'}
        hover={false}
        align="end"
        trigger={(props) => (
          <button {...props} className={`${facetClass(matched !== null)} hatch-steer-bar__view`}>
            <span className="hatch-facet__label">View</span>
            {matched && <span className="hatch-steer-bar__view-name">{matched.name}</span>}
            <MenuCaret />
          </button>
        )}
      >
        {BUILT_IN_VIEWS.map((b) => item(builtKey(b.slug), b.name, b.view))}
        {views.length > 0 && <hr className="hatch-menu__divider" />}
        {/* A saved view is what the choice of it resolves to. */}
        {views.map((v) => item(savedKey(v.id), v.name, resolveOpening(savedKey(v.id), views) ?? view))}
        {saved && (
          <>
            <hr className="hatch-menu__divider" />
            {act('Save current view', () => setDialog({ kind: 'save' }))}
            {matched?.kind === 'saved' && (
              <>
                {act(`Rename ${matched.name}`, () => setDialog({ kind: 'rename', saved: matched.saved }))}
                {act(`Remove ${matched.name}`, () => setDialog({ kind: 'remove', saved: matched.saved }))}
              </>
            )}
            {matched &&
              (saved.opens === matched.key
                ? act('Stop opening here', () => void opens(null))
                : act('Open the page at this one', () => void opens(matched.key)))}
          </>
        )}
      </Menu>
      {refusal && (
        <p className="text-danger hatch-steer-bar__refusal" role="alert">
          {refusal}
        </p>
      )}
      {dialog?.kind === 'save' && (
        <NameDialog
          title="Save current view"
          start={viewWords(view).slice(0, MOST_VIEW_NAME)}
          problemOf={(name) => nameProblem(name, views)}
          write={(name) => addReadinessView(name, viewQuery(view))}
          onSaved={onSaved}
          onClose={close}
        />
      )}
      {dialog?.kind === 'rename' && (
        <NameDialog
          title={`Rename ${dialog.saved.name}`}
          start={dialog.saved.name}
          problemOf={(name) => nameProblem(name, views, dialog.saved.id)}
          write={(name) => renameReadinessView(dialog.saved.id, name)}
          onSaved={onSaved}
          onClose={close}
        />
      )}
      {dialog?.kind === 'remove' && <RemoveDialog saved={dialog.saved} onSaved={onSaved} onClose={close} />}
    </div>
  );
}

/** Runs one write of the person's views, holding what was refused. */
function useViewWrite(onSaved: (fresh: SavedReadinessViews) => void, onClose: () => void) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const run = async (write: () => Promise<SavedReadinessViews>) => {
    setBusy(true);
    setError(null);
    try {
      onSaved(await write());
      onClose();
    } catch (err) {
      setError(message(err));
      setBusy(false);
    }
  };

  return { busy, error, run };
}

function NameDialog({
  title,
  start,
  problemOf,
  write,
  onSaved,
  onClose,
}: {
  title: string;
  start: string;
  problemOf: (name: string) => string | null;
  write: (name: string) => Promise<SavedReadinessViews>;
  onSaved: (fresh: SavedReadinessViews) => void;
  onClose: () => void;
}) {
  const [name, setName] = useState(start);
  const { busy, error, run } = useViewWrite(onSaved, onClose);
  const problem = problemOf(name);
  const save = () => {
    if (problem === null && !busy) void run(() => write(name.trim()));
  };
  /* An empty box says nothing: the dimmed press is enough. */
  const said = error ?? (name.trim() ? problem : null);

  return (
    <Modal open onClose={onClose} title={title}>
      <div className="hatch-area-dialog">
        <Field label={`Name (up to ${MOST_VIEW_NAME} characters)`}>
          <input
            value={name}
            disabled={busy}
            maxLength={MOST_VIEW_NAME}
            autoFocus
            onChange={(e) => setName(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') save();
            }}
            aria-label="View's name"
          />
        </Field>
        {said && (
          <p className="text-danger" role="alert">
            {said}
          </p>
        )}
        <div className="hatch-form-actions">
          <Button disabled={busy} onClick={onClose}>
            Cancel
          </Button>
          <Button variant="primary" loading={busy} disabled={problem !== null} onClick={save}>
            Save
          </Button>
        </div>
      </div>
    </Modal>
  );
}

function RemoveDialog({
  saved,
  onSaved,
  onClose,
}: {
  saved: SavedReadinessView;
  onSaved: (fresh: SavedReadinessViews) => void;
  onClose: () => void;
}) {
  const { busy, error, run } = useViewWrite(onSaved, onClose);

  return (
    <Modal open onClose={onClose} title={`Remove ${saved.name}?`}>
      <div className="hatch-area-dialog">
        <p>The list stays as it is. Only the saved view goes.</p>
        {error && (
          <p className="text-danger" role="alert">
            {error}
          </p>
        )}
        <div className="hatch-form-actions">
          <Button disabled={busy} onClick={onClose}>
            Leave it
          </Button>
          <Button variant="danger" loading={busy} onClick={() => void run(() => removeReadinessView(saved.id))}>
            Remove it
          </Button>
        </div>
      </div>
    </Modal>
  );
}
