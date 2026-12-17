import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Button, Card, EmptyState, PageHeader, SegmentedControl, Table } from '@hatch/ui';
import { getSearch, getStatuses } from '../api/client';
import { BulkChange, BulkOutcome } from '../components/BulkChange';
import { Facet } from '../components/Facet';
import { StatusPill } from '../components/StatusPill';
import { TypeBadge } from '../components/TypeBadge';
import { EMPTY_FORM, MAX_BULK } from '../lib/bulk';
import type { BulkForm } from '../lib/bulk';
import { tileFill } from '../lib/columns';
import { message } from '../lib/errors';
import { facetClass } from '../lib/facet';
import { createLedger } from '../lib/refresh';
import {
  EMPTY_SEARCH,
  SEARCH_MODES,
  hasMore,
  headTick,
  isSearching,
  loadAllPages,
  PREVIOUS_TITLES_LABEL,
  carriedLine,
  matchedWords,
  previousTitlesShown,
  readBulk,
  readFromBoard,
  readLeft,
  readingLine,
  readSearch,
  scrubbedProjectId,
  searchCsvHref,
  searchRequest,
  tickedLine,
  withBulk,
  writeSearch,
} from '../lib/search';
import { draftAfterAddress, draftIsWritten } from '../lib/typedDraft';
import { useLoaded } from '../lib/useLoaded';
import { useScope } from '../lib/useScope';
import { hasMultipleProjects, useProjects } from '../lib/useProjects';
import { ISSUE_TYPES } from '../types';
import type { IssueBulkResult, SearchHit, Status } from '../types';

/** How long the box waits after the last keystroke before it writes `q`. */
const DEBOUNCE_MS = 300;

/** `more` after `hits`, leaving out a hit already there: pages are asked for
    one after another, and an issue filed in between can shift the next. */
function appendHits(hits: SearchHit[], more: SearchHit[]): SearchHit[] {
  const have = new Set(hits.map((h) => h.card.key));
  return [...hits, ...more.filter((h) => !have.has(h.card.key))];
}

/**
 * Every issue, by its words and by when it was made or closed - a search box
 * over a table of hits, with a filter row beside it (Project, Type, Column,
 * Created and Closed ranges). Every field - the box's `q` included - is the
 * URL's and nowhere else, so Back undoes a change and pasting the link
 * reproduces it.
 *
 * Bulk edit is something done to what is found here, so it is drawn on this
 * page. Every hit has a tick, always, and none is ticked until a person ticks
 * it: a bulk edit changes the ticked hits and no others. `bulk=1` in the
 * address turns on the Change form above the table. It is the address's too,
 * but it is not a filter - it never reaches the request - and the ticks are
 * not the address's at all: they are this page's own, and any changed search
 * clears them.
 */
export function SearchPage() {
  const [params, setParams] = useSearchParams();
  const filters = readSearch(params);
  const bulk = readBulk(params);
  // Like bulk, not a filter: what the board's Open in Search carried, kept until
  // the first change of the search (`write` drops it, `setBulk` keeps it).
  const carried = readFromBoard(params);
  const left = readLeft(params);
  // A change of the search is written through here so the `bulk` switch rides
  // along: it is not part of what `writeSearch` writes.
  const write = (next: URLSearchParams, options?: { replace?: boolean }) =>
    setParams((prev) => withBulk(next, readBulk(prev)), options);
  const setBulk = (on: boolean) => setParams((prev) => withBulk(prev, on));

  const { data: statuses } = useLoaded<Status[]>(getStatuses);
  const { projects, loaded: projectsLoaded } = useProjects();
  const scope = useScope();
  // Derived from this page's own `projects`, not `scope.projects`: the
  // provider's list can land after this page's, and an empty one would scrub
  // a chosen project before the page's own list has arrived.
  const offered = useMemo(
    () => (scope.isScoped ? projects.filter((p) => scope.keys.includes(p.key)) : projects),
    [projects, scope.isScoped, scope.keys],
  );
  const columns = [...(statuses ?? [])].sort((a, b) => a.sortOrder - b.sortOrder);

  const [draft, setDraft] = useState(filters.q);
  const [lastQ, setLastQ] = useState(filters.q);
  // The URL's q changed from outside (Back, or a link reached from elsewhere)
  // - adjusted during render, the way InlineTitle re-syncs its own draft.
  if (filters.q !== lastQ) {
    setLastQ(filters.q);
    // The page's own write comes back as the draft trimmed, and the box keeps
    // what was typed; only another q replaces it.
    const next = draftAfterAddress(draft, filters.q);
    if (next !== draft) setDraft(next);
  }

  useEffect(() => {
    if (draftIsWritten(draft, filters.q)) return;
    const timer = setTimeout(() => {
      write(writeSearch({ ...filters, q: draft }), { replace: true });
    }, DEBOUNCE_MS);
    return () => clearTimeout(timer);
    // filters.q, not filters: a re-render with the same q (loading, statuses
    // arriving) must not restart the timer, or a quick re-render could starve it.
  }, [draft, filters.q, setParams]);

  // A project in the URL that the scope no longer offers reads as none chosen.
  useEffect(() => {
    if (!projectsLoaded) return;
    const scrubbed = scrubbedProjectId(filters.projectId, offered);
    if (scrubbed !== filters.projectId) write(writeSearch({ ...filters, projectId: scrubbed }), { replace: true });
  }, [offered, projectsLoaded, filters.projectId]);

  const [hits, setHits] = useState<SearchHit[]>([]);
  const [total, setTotal] = useState(0);
  const [readAs, setReadAs] = useState<'hql' | 'text' | null>(null);
  const [hqlHint, setHqlHint] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadingMore, setLoadingMore] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [ledger] = useState(createLedger);

  const [loadingAll, setLoadingAll] = useState(false);
  // The keys a person has ticked. A hit is ticked only when its key is here.
  const [tickedKeys, setTickedKeys] = useState<Set<string>>(new Set());
  const [form, setForm] = useState<BulkForm>(EMPTY_FORM);
  const [result, setResult] = useState<IssueBulkResult | null>(null);
  // Bumped after an Apply: the search runs again from its first page, and the
  // key - which clears the last result - does not change.
  const [reload, setReload] = useState(0);

  // The scope rides along: with no project chosen the request is the scope's,
  // so a changed scope is a changed search.
  const key = `${writeSearch(filters).toString()}#${scope.keys.join(',')}`;

  useEffect(() => {
    const ticket = ledger.begin();
    setHits([]);
    setTotal(0);
    setReadAs(null);
    setHqlHint(null);
    setLoading(true);
    setLoadingMore(false);
    setLoadingAll(false);
    setError(null);

    getSearch(searchRequest(filters, 0, scope.ids)).then(
      (result) => {
        if (!ledger.isCurrent(ticket)) return;
        setHits(result.hits);
        // A reload after an Apply: a key ticked from a later page is no longer
        // listed, and must not come back ticked with a later Show more.
        const listed = new Set(result.hits.map((hit) => hit.card.key));
        setTickedKeys((prev) => new Set([...prev].filter((k) => listed.has(k))));
        setTotal(result.total);
        setReadAs(result.readAs);
        setHqlHint(result.hqlHint);
        setLoading(false);
      },
      (err: unknown) => {
        if (!ledger.isCurrent(ticket)) return;
        setError(message(err));
        setLoading(false);
      },
    );

    return () => ledger.invalidate();
    // key, not filters: it is the same string for an unchanged search, so a
    // re-render that leaves the search alone does not reload it.
  }, [key, reload]);

  // A changed search starts over: nothing ticked, the last result gone. A
  // reload leaves both alone, so what an Apply says stays up while it re-runs.
  useEffect(() => {
    setTickedKeys(new Set());
    setResult(null);
  }, [key]);

  // Bulk edit off - the button, or Back - puts the form's state away. The
  // ticks are not the form's: they stay.
  useEffect(() => {
    if (bulk) return;
    setForm(EMPTY_FORM);
    setResult(null);
  }, [bulk]);

  function showMore() {
    const ticket = ledger.begin();
    setLoadingMore(true);
    setError(null);

    getSearch(searchRequest(filters, hits.length, scope.ids)).then(
      (result) => {
        if (!ledger.isCurrent(ticket)) return;
        setHits((prev) => appendHits(prev, result.hits));
        setTotal(result.total);
        setLoadingMore(false);
      },
      (err: unknown) => {
        if (!ledger.isCurrent(ticket)) return;
        setError(message(err));
        setLoadingMore(false);
      },
    );
  }

  function loadAll() {
    const ticket = ledger.begin();
    setLoadingAll(true);
    setError(null);

    void (async () => {
      try {
        let more: SearchHit[] = [];
        let latestTotal = total;
        // One after another, a route's worth each: the route holds 200 a page.
        for (const page of loadAllPages(hits.length, total)) {
          const next = await getSearch(searchRequest(filters, page.offset, scope.ids, page.limit));
          if (!ledger.isCurrent(ticket)) return;
          more = [...more, ...next.hits];
          latestTotal = next.total;
        }
        setHits((prev) => appendHits(prev, more));
        setTotal(latestTotal);
      } catch (err) {
        if (ledger.isCurrent(ticket)) setError(message(err));
      } finally {
        if (ledger.isCurrent(ticket)) setLoadingAll(false);
      }
    })();
  }

  const ticked = hits.filter((hit) => tickedKeys.has(hit.card.key));
  const head = headTick(hits.length, ticked.length);
  const headRef = useRef<HTMLInputElement>(null);
  // `indeterminate` is a DOM property, not an attribute.
  useEffect(() => {
    if (headRef.current) headRef.current.indeterminate = head === 'mixed';
  }, [head, loading]);
  const canBulk = !loading && hits.length > 0;
  const loadable = loadAllPages(hits.length, total).length > 0;

  function setTick(key: string, on: boolean) {
    const next = new Set(tickedKeys);
    if (on) next.add(key);
    else next.delete(key);
    setTickedKeys(next);
  }

  return (
    <div className="hatch-page">
      <PageHeader title="Search" description="Every issue, by its words and by when it was made or closed." />

      <div className="hatch-board-filters hatch-search-filters">
        <div className="hatch-search-bar">
          {/* type="search" on purpose; base.css says why. */}
          <input
            type="search"
            className={`hatch-board-search hatch-search-box${draft.trim() !== '' ? ' hatch-board-search--lit' : ''}`}
            aria-label="Search issues"
            placeholder="Search titles, comments… or write HQL"
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
          />

          <SegmentedControl
            label="Read the box as"
            options={SEARCH_MODES}
            value={filters.mode}
            onSelect={(mode) => write(writeSearch({ ...filters, q: draft, mode }))}
          />

          <Link to="/docs/hql#the-search-page">About HQL</Link>
        </div>

        {(readAs !== null || carried) && (
          <p className="text-muted hatch-search-reading" aria-live="polite">
            {readAs !== null && readingLine(readAs)}
            {readAs !== null && carried && ' '}
            {carried && carriedLine(left)}
            {hqlHint !== null && ` ${hqlHint}`}
          </p>
        )}

        {hasMultipleProjects(offered) && (
          <Facet
            label="Project"
            lit={filters.projectId !== ''}
            value={filters.projectId}
            options={[
              { value: '', text: scope.isScoped ? 'All in scope' : 'All projects' },
              ...offered.map((project) => ({ value: String(project.id), text: `${project.key} — ${project.name}` })),
            ]}
            onChange={(projectId) => write(writeSearch({ ...filters, projectId }))}
          />
        )}

        <Facet
          label="Type"
          lit={filters.type !== ''}
          value={filters.type}
          options={[{ value: '', text: 'Any type' }, ...ISSUE_TYPES.map((type) => ({ value: type, text: type }))]}
          onChange={(type) => write(writeSearch({ ...filters, type }))}
        />

        <Facet
          label="Column"
          lit={filters.statusId !== ''}
          value={filters.statusId}
          options={[
            { value: '', text: 'Any column' },
            ...columns.map((status) => ({ value: String(status.id), text: status.name })),
          ]}
          onChange={(statusId) => write(writeSearch({ ...filters, statusId }))}
        />

        <label className={`${facetClass(filters.createdFrom !== '' || filters.createdTo !== '')} hatch-search-range`}>
          <span className="hatch-facet__label">Created</span>
          <input
            type="date"
            aria-label="Created from"
            value={filters.createdFrom}
            onChange={(e) => write(writeSearch({ ...filters, createdFrom: e.target.value }))}
          />
          <span aria-hidden="true">–</span>
          <input
            type="date"
            aria-label="Created to"
            value={filters.createdTo}
            onChange={(e) => write(writeSearch({ ...filters, createdTo: e.target.value }))}
          />
        </label>

        <label className={`${facetClass(filters.closedFrom !== '' || filters.closedTo !== '')} hatch-search-range`}>
          <span className="hatch-facet__label">Closed</span>
          <input
            type="date"
            aria-label="Closed from"
            value={filters.closedFrom}
            onChange={(e) => write(writeSearch({ ...filters, closedFrom: e.target.value }))}
          />
          <span aria-hidden="true">–</span>
          <input
            type="date"
            aria-label="Closed to"
            value={filters.closedTo}
            onChange={(e) => write(writeSearch({ ...filters, closedTo: e.target.value }))}
          />
        </label>

        {(isSearching(filters) || draft !== '') && (
          <button
            type="button"
            className="hatch-filter-clear"
            onClick={() => {
              setDraft('');
              write(writeSearch(EMPTY_SEARCH));
            }}
          >
            Reset
          </button>
        )}
      </div>

      {bulk && result && <BulkOutcome result={result} inScope={scope.inScope} />}

      <div className="hatch-search-results-line">
        {canBulk && (
          <p className="text-muted" aria-live="polite">
            {tickedLine(hits.length, total, ticked.length)}
          </p>
        )}
        <Button variant={bulk ? 'primary' : 'secondary'} aria-pressed={bulk} disabled={!canBulk} onClick={() => setBulk(!bulk)}>
          Bulk edit
        </Button>
        {!canBulk && !loading && <span className="text-muted">Bulk edit needs results.</span>}
        {canBulk && (
          <>
            <a className="hatch-search-csv" href={searchCsvHref(filters, scope.ids)} download title="Every match, ticked or not">
              Download CSV
            </a>
            <span className="text-muted">every match, ticked or not</span>
          </>
        )}
      </div>

      {loading && <p className="text-muted">Searching…</p>}

      {!loading && error && hits.length === 0 && <p className="text-danger">{error}</p>}

      {!loading && !error && hits.length === 0 && <EmptyState message="Nothing matches." />}

      {!loading && hits.length > 0 && (
        <>
          {error && <p className="text-danger">{error}</p>}

          {bulk && statuses && (
            <BulkChange
              form={form}
              onForm={setForm}
              selected={ticked.map((hit) => hit.card)}
              statuses={statuses}
              projects={projects}
              scopeIds={scope.ids}
              candidates={hits.map((hit) => hit.card)}
              onApplied={(applied) => {
                setResult(applied);
                setReload((n) => n + 1);
              }}
              onClose={() => setBulk(false)}
            />
          )}

          {bulk && total > MAX_BULK && (
            <p className="text-muted hatch-search-bulk-line" aria-live="polite">
              This search matches {total}. One bulk edit takes {MAX_BULK} at most: narrow the search.
            </p>
          )}

          <Card flush>
            <Table>
              <thead>
                <tr>
                  <th className="hatch-search-tick">
                    <input
                      ref={headRef}
                      type="checkbox"
                      aria-label="Tick every hit"
                      checked={head === 'all'}
                      onChange={() => setTickedKeys(new Set(head === 'all' ? [] : hits.map((hit) => hit.card.key)))}
                    />
                  </th>
                  <th>Issue</th>
                  <th>Type</th>
                  <th>Title</th>
                  <th>Column</th>
                  <th>Project</th>
                  <th>Created</th>
                  <th>Closed</th>
                  <th>Matched</th>
                </tr>
              </thead>
              <tbody>
                {hits.map((hit) => {
                  const status = statuses?.find((s) => s.id === hit.card.statusId);
                  const words = matchedWords(hit.matched);
                  const previousTitles = previousTitlesShown(hit);

                  return (
                    <tr key={hit.card.key}>
                      <td>
                        <input
                          type="checkbox"
                          aria-label={`Include ${hit.card.key}`}
                          checked={tickedKeys.has(hit.card.key)}
                          onChange={(e) => setTick(hit.card.key, e.target.checked)}
                        />
                      </td>
                      <td>
                        <Link to={`/issues/${hit.card.key}`}>{hit.card.key}</Link>
                      </td>
                      <td>
                        <TypeBadge type={hit.card.type} fill={tileFill(statuses ?? [], hit.card.statusId)} />
                      </td>
                      <td>
                        {hit.card.title}
                        {previousTitles.length > 0 && (
                          <div className="hatch-search-previous text-muted">
                            {PREVIOUS_TITLES_LABEL}
                            <ul aria-label="Previous titles">
                              {previousTitles.map((title) => (
                                <li key={title}>{title}</li>
                              ))}
                            </ul>
                          </div>
                        )}
                      </td>
                      <td>
                        {status ? <StatusPill status={status} /> : <span>#{hit.card.statusId}</span>}
                      </td>
                      <td>{hit.card.projectKey}</td>
                      <td className="text-muted">{new Date(hit.createdAt).toLocaleDateString()}</td>
                      <td className="text-muted">{hit.closedAt ? new Date(hit.closedAt).toLocaleDateString() : ''}</td>
                      <td>{words && <span className="text-muted">{words}</span>}</td>
                    </tr>
                  );
                })}
              </tbody>
            </Table>
          </Card>

          {hasMore(hits.length, total) && (
            <div className="hatch-form-actions">
              <Button onClick={showMore} loading={loadingMore} disabled={loadingAll}>
                Show more
              </Button>
              {bulk && loadable && (
                <Button onClick={loadAll} loading={loadingAll} disabled={loadingMore}>
                  Load all
                </Button>
              )}
            </div>
          )}
        </>
      )}
    </div>
  );
}
