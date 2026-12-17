import { useEffect, useId, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import type { Assignee, IssueCard, Project } from '../types';
import { DEFAULT_FILTER, filedByFacets, isFiltering, toggleBlocked, toggleWaiting, typeCounts } from '../lib/filter';
import type { CardFilter, ContributionChoice } from '../lib/filter';
import { Facet } from './Facet';
import { facetClass } from '../lib/facet';
import { TypesFacet } from './TypesFacet';
import { FiledByFacet } from './FiledByFacet';
import { MoreFilters, assigneeOptions } from './MoreFilters';
import { hasMultipleProjects } from '../lib/useProjects';
import { scrollOpenPanelIntoSection } from '../lib/scrollPanelIntoSection';
import { boardSearch } from '../lib/boardSearch';
import { behindTooltip } from '../lib/search';

/** Where Open in Search goes, and what it leaves behind: `/search?q=…&from=board`
    and one `left` for each part of the filter Search cannot ask. */
function openInSearch(filter: CardFilter, cards: IssueCard[], doneHorizonHours: number | null) {
  const { q, left } = boardSearch(filter, cards, doneHorizonHours);
  const params = new URLSearchParams();
  if (q !== '') params.set('q', q);
  params.set('from', 'board');
  for (const value of left) params.append('left', value);
  return { to: `/search?${params}`, left };
}

/**
 * What the board is showing: a search box, a project, the types, two switches (Needs me, Blocked) and
 * an assignee and who filed (both behind "…" on a desktop), all in one look (see `.hatch-facet`). A control holding its
 * default sits at rest and one holding anything else is tinted, so the bar reads
 * as "what have I changed" and not as three-of-four-lit.
 *
 * Both are the browser's - the board already holds every issue in the house
 * (BoardDto arrives in one request), so filtering is a pass over an array and
 * not a round trip. That matters for more than speed: a filter that refetched
 * would drop the drag in progress and would make typing into the box a
 * conversation with the server.
 *
 * A browser's first visit opens the board on every type (DEFAULT_FILTER); after
 * that it opens on the types last chosen there, and Reset returns to the
 * default. None is a choice too: it leaves the board blank on purpose, and the
 * bar says so.
 */
export function BoardFilters({
  filter,
  onChange,
  assignees,
  projects,
  cards,
  doneHorizonHours,
  onBeforeOpen,
  showing,
  total,
  scoped = false,
  collapsed = false,
  trailing,
  inSection,
}: {
  filter: CardFilter;
  onChange: (next: CardFilter) => void;
  /** The whole board's cards, for the counts in the Types panel and the list of
      who filed - not the visible ones, so choosing a type does not shrink the
      list it was chosen from. */
  cards: IssueCard[];
  /** The board's Done fold in hours, or null when it has none: Open in Search
      writes it into the query, so the same issues are found there. */
  doneHorizonHours: number | null;
  /** Runs when Open in Search is pressed, before the page changes - the board
      keeps its filter on the history entry here, so Back finds it. */
  onBeforeOpen?: () => void;
  /** The assignees this board actually has cards for - see assigneeFacets. */
  assignees: Assignee[];
  /** The projects to offer - under a scope, the ones it names rather than
      every project; see BoardPage's `offered`. */
  projects: Project[];
  /** How many cards survive the filter, and how many there are - the count is the only feedback a search box gives. */
  showing: number;
  total: number;
  /** A scope is narrowing `projects` already, so the picker's empty choice
      reads "All in scope" rather than "All projects". */
  scoped?: boolean;
  /** Folds everything past the search box behind a "Filters" button - the
      phone row (BoardPage): the line holds the search box and the button and
      never wraps, and the rest is a section under it, one press away. */
  collapsed?: boolean;
  /** Placed at the right end of the row, on whichever line it wraps to; the row does not learn what it is.
      Not drawn when `collapsed`: the phone has `inSection` instead. */
  trailing?: ReactNode;
  /** Drawn in the collapsed section after the filters, each child a group of
      its own - Go to Work and its status, then the work queue and the view
      switch (BoardPage). Not drawn off the phone, which has no section. */
  inSection?: ReactNode;
}) {
  const filtering = isFiltering(filter);
  /* Closed on every open and never stored: a phone's header starts as one line. */
  const [open, setOpen] = useState(false);
  const sectionId = useId();
  const sectionRef = useRef<HTMLDivElement>(null);
  const filers = filedByFacets(cards);

  /* The pinned board caps the section and scrolls it (App.css), and a menu panel
     opens under its trigger, so one can open below the visible edge: when a panel
     opens, bring it into view inside the section. */
  useEffect(() => {
    const section = sectionRef.current;
    if (!section || typeof MutationObserver === 'undefined') return;
    const show = () => scrollOpenPanelIntoSection(section);
    const watch = new MutationObserver(show);
    watch.observe(section, { subtree: true, attributes: true, attributeFilter: ['class'] });
    /* The panel slides in, so the section only grows to hold it once that ends. */
    section.addEventListener('transitionend', show);
    return () => {
      watch.disconnect();
      section.removeEventListener('transitionend', show);
    };
  }, [collapsed]);

  const opener = filtering && showing > 0 ? openInSearch(filter, cards, doneHorizonHours) : null;

  const count = filtering ? (
    <span className="hatch-filter-count">
      {showing} of {total}
    </span>
  ) : null;

  const rest = (
    <>
      {/* Drawn only when there is a choice to make - the same rule, and the
          same option text, as the picker on the Plan page. One project makes
          this a control with a single option, and Hatch ships to operators
          who will have several. */}
      {hasMultipleProjects(projects) && (
        <Facet
          label="Project"
          lit={filter.project !== ''}
          value={filter.project}
          options={[
            { value: '', text: scoped ? 'All in scope' : 'All projects', short: 'All' },
            ...projects.map((project) => ({
              value: project.key,
              text: `${project.key} — ${project.name}`,
              short: project.key,
            })),
          ]}
          onChange={(project) => onChange({ ...filter, project })}
        />
      )}

      <TypesFacet filter={filter} counts={typeCounts(cards)} onChange={onChange} />

      {/* Its own switch beside the types rather than a fifth type: a
          card waiting on an answer is not a kind of work, it is work that has
          stopped, and it is the first thing to look for when the board has. */}
      <button
        type="button"
        className={facetClass(filter.waiting)}
        aria-pressed={filter.waiting}
        title="Cards holding a question nobody has answered"
        onClick={() => onChange(toggleWaiting(filter))}
      >
        Needs me
      </button>

      {/* Show-only, beside Needs me: the cards the work queue says nothing
          will move, so the list can be seen and made shorter. */}
      <button
        type="button"
        className={facetClass(filter.blocked)}
        aria-pressed={filter.blocked}
        title="Cards no pass and no live runner will move"
        onClick={() => onChange(toggleBlocked(filter))}
      >
        Blocked
      </button>

      {/* Contributions are cards that came from outside - see lib/contribution.ts.
          A choice of three rather than a switch: alone is for reviewing what
          has come in, hidden is for the day the board should be the house's own. */}
      <Facet
        label="Contributions"
        lit={filter.contributions !== 'all'}
        value={filter.contributions}
        options={[
          { value: 'all', text: 'With everything', short: 'All' },
          { value: 'only', text: 'Alone', short: 'Only' },
          { value: 'hidden', text: 'Hidden' },
        ]}
        onChange={(contributions) => onChange({ ...filter, contributions: contributions as ContributionChoice })}
      />

      {/* Assignee and Filed by are the rarely used filters, so on the desktop row
          they sit behind "…" (MoreFilters) to keep the row on one line. The
          phone row has the room inside its Filters section and keeps them
          inline. */}
      {collapsed ? (
        <>
          <Facet
            label="Assignee"
            lit={filter.assignee !== ''}
            value={filter.assignee}
            options={assigneeOptions(assignees)}
            onChange={(assignee) => onChange({ ...filter, assignee })}
          />
          <FiledByFacet filter={filter} filers={filers} onChange={onChange} />
        </>
      ) : (
        <MoreFilters filter={filter} assignees={assignees} filedBy={filers} onChange={onChange} />
      )}

      {!collapsed && count}
      {filtering && (
        <button
          type="button"
          className="hatch-filter-reset"
          aria-label="Reset filters"
          title="Reset filters"
          onClick={() => onChange({ ...DEFAULT_FILTER })}
        >
          <svg className="hatch-filter-reset-glyph" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
            <path d="M6 6l12 12M18 6L6 18" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" />
          </svg>
        </button>
      )}
      {/* The same issues, asked of the server: the filter written as HQL. Last
          in the row, and on the phone last in the Filters group. Not drawn for
          a filter that shows no card - there is nothing to open. */}
      {opener && (
        <Link
          className="hatch-filter-open-search"
          to={opener.to}
          title={behindTooltip(opener.left)}
          onClick={onBeforeOpen}
        >
          Open in Search
        </Link>
      )}
    </>
  );

  /* type="search" on purpose; base.css says why. */
  const search = (
    <input
      type="search"
      className={`hatch-board-search${filter.query.trim() !== '' ? ' hatch-board-search--lit' : ''}`}
      value={filter.query}
      placeholder="Search…"
      aria-label="Search the board"
      onChange={(e) => onChange({ ...filter, query: e.target.value })}
    />
  );

  return (
    <div className="hatch-board-filters">
      {collapsed ? (
        <>
          {/* The closed line says a filter is set by tinting the button and
              drawing the count beside it; Reset stays inside the section. */}
          <div className="hatch-board-filters-line">
            {search}
            {count}
            <button
              type="button"
              className={`${facetClass(filtering)} hatch-board-filters-toggle`}
              aria-expanded={open}
              aria-controls={sectionId}
              onClick={() => setOpen((v) => !v)}
            >
              Filters
            </button>
          </div>
          {/* Kept mounted, only hidden: what it holds keeps its state. */}
          <div id={sectionId} ref={sectionRef} className="hatch-board-filters-more" hidden={!open}>
            <div className="hatch-board-filters-group">{rest}</div>
            {inSection}
          </div>
        </>
      ) : (
        <>
          {search}
          {rest}
          {trailing && <div className="hatch-filter-trailing">{trailing}</div>}
        </>
      )}
    </div>
  );
}
