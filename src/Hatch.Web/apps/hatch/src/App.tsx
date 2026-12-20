import { Fragment, useEffect } from 'react';
import { NavLink, Navigate, Route, Routes, matchPath, useLocation } from 'react-router-dom';
import { Menu, TopBar } from '@hatch/ui';
import './App.css';
import { AssistantPanel, AssistantPanelProvider } from './components/AssistantPanel';
import { AttentionProvider } from './components/AttentionProvider';
import { ConfirmationsProvider } from './components/Confirmations';
import { ConsoleProvider } from './components/ConsoleProvider';
import { NavAttention } from './components/NavAttention';
import { NewerHatchNotice } from './components/NewerHatchNotice';
import { NavBuild } from './components/NavBuild';
import { NewIssueButton } from './components/NewIssueButton';
import { NavLocalPerson } from './components/NavLocalPerson';
import { NavSetupPrompt } from './components/NavSetupPrompt';
import { NavUtilization } from './components/NavUtilization';
import { PeckEntry } from './components/PeckEntry';
import { PrimaryNav } from './components/PrimaryNav';
import { PullToRefresh } from './components/PullToRefresh';
import { ScopeControl } from './components/ScopeControl';
import { DesignIndexPage, DesignPage } from './design/DesignPage';
import { HomeRoute } from './pages/HomeRoute';
import { AmbitionsPage } from './pages/AmbitionsPage';
import { AssistantPage } from './pages/AssistantPage';
import { AmbitionsPrintPage } from './pages/AmbitionsPrintPage';
import { ReadinessPage } from './pages/ReadinessPage';
import { BallotPage } from './pages/BallotPage';
import { BoardPage } from './pages/BoardPage';
import { PlanPage } from './pages/PlanPage';
import { DreamsPage } from './pages/DreamsPage';
import { PitchesPage } from './pages/PitchesPage';
import { ReportsPage } from './pages/ReportsPage';
import { bulkRedirectPath } from './lib/search';
import { SearchPage } from './pages/SearchPage';
import { TimelinePage } from './pages/TimelinePage';
import { CumulativeFlowPage } from './pages/CumulativeFlowPage';
import { ActivityReportPage } from './pages/ActivityReportPage';
import { ChangelogReportPage } from './pages/ChangelogReportPage';
import { ConsumptionReportPage } from './pages/ConsumptionReportPage';
import { DecisionsOwedReportPage } from './pages/DecisionsOwedReportPage';
import { ReworkReportPage } from './pages/ReworkReportPage';
import { WipReportPage } from './pages/WipReportPage';
import { TimeSplitReportPage } from './pages/TimeSplitReportPage';
import { LeaderboardPage } from './pages/LeaderboardPage';
import { IssueRoute } from './pages/IssueRoute';
import { ProjectsPage } from './pages/ProjectsPage';
import { StatusesPage } from './pages/StatusesPage';
import { PlaybooksPage } from './pages/PlaybooksPage';
import { RunnersLayout, RunnersIndex } from './components/RunnersLayout';
import { RunnerDetail } from './components/RunnerDetail';
import { HistoryPage } from './pages/HistoryPage';
import { ImportPage } from './pages/ImportPage';
import { DocsPage } from './pages/DocsPage';
import { RunnerPage } from './pages/RunnerPage';
import { GoosePage } from './pages/GoosePage';
import { UsersPage } from './pages/UsersPage';
import { ChatPage } from './pages/ChatPage';
import { SettingsPage } from './pages/SettingsPage';
import { appHref } from './lib/basename';
import { MeProvider, useMe } from './lib/useMe';
import { PeckProvider, usePeck } from './lib/usePeck';
import { ClockedInProvider } from './lib/useClockedIn';
import { UnseenRepliesProvider, useHeldRunners, useUnseenReplies } from './lib/useUnseenReplies';
import { ClockedInRow } from './components/ClockedInMark';
import { scopedPath, scopeTitle } from './lib/scope';
import { usePageTitle, PageTitleProvider } from './lib/usePageTitle';
import { ScopeProvider, useScope } from './lib/useScope';
import { ASSISTANT_ROW, ASSISTANT_WAITING, HOME, PECK_ROW, assistantHolding, homeLabel, isHomeCurrent, navRows } from './lib/nav';
import { usePhone } from './lib/viewport';
import { usePullToRefresh } from './lib/usePullToRefresh';

/** The old Bulk edit address: bulk edit is done from Search now, so this opens
    it there - in place of its own history entry, so Back does not return here. */
function BulkRedirect() {
  const { search } = useLocation();
  return <Navigate to={bulkRedirectPath(search)} replace />;
}

export function App() {
  const { pathname } = useLocation();

  /* The progress report on paper is drawn alone: above every provider the shell
     is made of, so none of what they read is asked for, and with no chrome. It
     is no <Route> below, since it is never drawn inside the shell. */
  if (matchPath('/ambitions/print', pathname)) return <AmbitionsPrintPage />;

  return (
    <MeProvider>
      <PeckProvider>
        <ClockedInProvider>
          <UnseenRepliesProvider>
            <AttentionProvider>
              <ScopeProvider>
                <PageTitleProvider>
                  <AppShell />
                </PageTitleProvider>
              </ScopeProvider>
            </AttentionProvider>
          </UnseenRepliesProvider>
        </ClockedInProvider>
      </PeckProvider>
    </MeProvider>
  );
}

function AppShell() {
  const { me, isAdmin } = useMe();
  const peck = usePeck();
  const replyWaiting = useUnseenReplies() > 0;
  const held = useHeldRunners();
  const holding = held.length > 0;
  const isPhone = usePhone();
  const location = useLocation();
  const pull = usePullToRefresh();
  // ScopeProvider has already loaded the project list; a second useProjects()
  // here would be a second fetch.
  const { keys, allProjects, setScope, applyProject } = useScope();

  const { title: pageTitle } = usePageTitle();

  // The only document.title write in the app: the title a page has given
  // (an issue's), else the scope's. `keys` keeps its identity until the scope
  // changes, so this runs on a change of scope or page title, not on a render.
  useEffect(() => {
    document.title = pageTitle ?? scopeTitle(keys);
  }, [keys, pageTitle]);

  return (
    /* Above <Routes> and inside the router: a confirmation chicklet is raised
       on the board and then read on the issue page it links to, so the stack
       has to outlive the navigation between them - and its Undo has to work
       from either. */
    <ConfirmationsProvider>
      <AssistantPanelProvider>
        <ConsoleProvider>
          <div className="hatch-app">
            <PullToRefresh {...pull} />
            <TopBar
              appName="Hatch"
              homeHref={appHref(scopedPath(HOME, keys))}
              /* The bar has no Board word: the logo is the way home, so it is
                 named for where it goes - the board, unless the person chose
                 Ambitions or Readiness as their home screen on Settings. */
              homeLabel={homeLabel(me?.home)}
              homeCurrent={isHomeCurrent(location.pathname, me?.home)}
              width="full"
              /* Below the phone breakpoint PrimaryNav is absent rather than
                 hidden by CSS - its triggers must not sit in the tab order when
                 the same pages are reached from the gear's panel instead. The
                 scope control stays, compact, right after the logo: it is the
                 one control in the bar that gives way for room. */
              leading={
                isPhone ? (
                  <ScopeControl compact projects={allProjects} keys={keys} onChange={setScope} onApply={applyProject} />
                ) : (
                  <>
                    <PeckEntry />
                    <PrimaryNav tone="accent" />
                    <ScopeControl projects={allProjects} keys={keys} onChange={setScope} onApply={applyProject} />
                  </>
                )
              }
              trailing={
                <>
                  {/* First, so it is where the eye lands on the right of every
                      page: New issue, here and on `c`. */}
                  <NewIssueButton />
                  {/* What the bar says about this session rather than about the
                      board. Draws nothing until a runner of mine has reported a
                      reading - a fresh install, and anybody who has never run
                      one, are both in that state. */}
                  <NavUtilization compact={isPhone} />
                  {/* Last, at the right end of the bar: whether the loop is
                      waiting on a person. Unlike the one above it this always draws
                      something - "nothing is waiting" is an answer, and it is the
                      one it gives most of the time. */}
                  <NavAttention compact={isPhone} />
                </>
              }
              /* The phone has no bar entries, so the gear says a reply waits. */
              menuMark={isPhone && holding ? 'held' : isPhone && replyWaiting ? 'unread' : undefined}
              menu={
                <>
                  {isPhone && (
                    /* Everything the primary nav shows on the desk, flattened -
                       order: -1 in App.css draws this ahead of Theme without
                       TopBar.tsx's own DOM order (Theme first) ever changing. */
                    <div className="hatch-phone-menu">
                      {navRows(isAdmin, me?.home, peck).map((row, index, rows) => (
                        <Fragment key={row.to}>
                          {/* A top-level row after a group's rows (Docs) has no
                              heading to set it apart, so it gets a rule. */}
                          {index > 0 && row.groupLabel === null && rows[index - 1].groupLabel !== null ? (
                            <hr className="hatch-menu__divider" />
                          ) : null}
                          {row.groupLabel !== null && row.groupLabel !== rows[index - 1]?.groupLabel ? (
                            <div className="hatch-menu__row">
                              <span className="hatch-menu__row-label">{row.groupLabel}</span>
                            </div>
                          ) : null}
                          {row.to === ASSISTANT_ROW.to ? (
                            <>
                              <Menu.Item
                                as={NavLink}
                                to={row.to}
                                className="hatch-assistant-entry"
                                aria-label={holding ? assistantHolding(held) : replyWaiting ? ASSISTANT_WAITING : undefined}
                              >
                                {(holding || replyWaiting) && (
                                  <i
                                    className={`hatch-assistant-mark${holding ? ' hatch-assistant-mark--held' : ''}`}
                                    aria-hidden="true"
                                  />
                                )}
                                {row.label}
                              </Menu.Item>
                              {/* It and Search are both top-level, so no rule would fall between them by itself. */}
                              <hr className="hatch-menu__divider" />
                            </>
                          ) : row.to === PECK_ROW.to ? (
                            /* Another app: an anchor that loads a new page in
                               this window, which the board's router never sees. */
                            <>
                              <Menu.Item href={row.to}>{row.label}</Menu.Item>
                              {/* The clocked-in mark, with the Peck row. */}
                              <ClockedInRow />
                            </>
                          ) : (
                            <Menu.Item as={NavLink} to={row.to} end={row.end}>
                              {row.label}
                            </Menu.Item>
                          )}
                        </Fragment>
                      ))}
                    </div>
                  )}
                  <Menu.Item as={NavLink} to="/settings">Settings</Menu.Item>
                  {/* Docs is a page of this app. On the phone it is already in the
                      panel above, from navRows, so it is drawn here only on the
                      desk, where the primary nav has no room for it behind a menu. */}
                  {!isPhone && <Menu.Item as={NavLink} to="/docs">Docs</Menu.Item>}
                  {/* The line that brings somebody new on, one press from any page.
                      Absent from a build stamped with no setup guide. */}
                  <NavSetupPrompt />
                  {me ? (
                    <>
                      <hr className="hatch-menu__divider" />
                      <div className="hatch-menu__row">
                        <NavLocalPerson />
                      </div>
                    </>
                  ) : null}
                  <NavBuild />
                </>
              }
            />

            <NewerHatchNotice />
            <div className="hatch-content-row">
              <main className="hatch-content">
                <Routes>
                  <Route path="/" element={<HomeRoute />} />
                  <Route path="/board" element={<BoardPage />} />
                  <Route path="/ballot" element={<BallotPage />} />
                  <Route path="/plan" element={<PlanPage />} />
                  <Route path="/ambitions" element={<AmbitionsPage />} />
                  <Route path="/readiness" element={<ReadinessPage />} />
                  <Route path="/dreams" element={<DreamsPage />} />
                  <Route path="/pitches" element={<PitchesPage />} />
                  <Route path="/reports" element={<ReportsPage />} />
                  <Route path="/reports/timeline" element={<TimelinePage />} />
                  <Route path="/reports/cumulative-flow" element={<CumulativeFlowPage />} />
                  <Route path="/reports/changelog" element={<ChangelogReportPage />} />
                  <Route path="/reports/consumption" element={<ConsumptionReportPage />} />
                  <Route path="/reports/activity" element={<ActivityReportPage />} />
                  <Route path="/reports/rework" element={<ReworkReportPage />} />
                  <Route path="/reports/decisions" element={<DecisionsOwedReportPage />} />
                  <Route path="/reports/wip" element={<WipReportPage />} />
                  <Route path="/reports/time-split" element={<TimeSplitReportPage />} />
                  <Route path="/search" element={<SearchPage />} />
                  <Route path="/leaderboard" element={<LeaderboardPage />} />
                  <Route path="/bulk" element={<BulkRedirect />} />
                  <Route path="/projects" element={<ProjectsPage />} />
                  <Route path="/statuses" element={<StatusesPage />} />
                  <Route path="/playbooks" element={<PlaybooksPage />} />
                  <Route path="/design" element={<DesignIndexPage />} />
                  <Route path="/design/:slug" element={<DesignPage />} />
                  <Route path="/runners" element={<RunnersLayout />}>
                    <Route index element={<RunnersIndex />} />
                    <Route path=":name" element={<RunnerDetail />} />
                  </Route>
                  <Route path="/goose" element={<GoosePage />} />
                  <Route path="/changelog" element={<Navigate to="/reports/changelog" replace />} />
                  <Route path="/history" element={<HistoryPage />} />
                  <Route path="/issues/:key" element={<IssueRoute />} />
                  <Route path="/import" element={<ImportPage />} />
                  <Route path="/runner" element={<RunnerPage />} />
                  <Route path="/settings" element={<SettingsPage />} />
                  <Route path="/users" element={<UsersPage />} />
                  <Route path="/chat" element={<ChatPage />} />
                  <Route path="/assistant" element={<AssistantPage />} />
                  <Route path="/assistant/:id" element={<AssistantPage />} />
                  <Route path="/docs" element={<DocsPage />} />
                  <Route path="/docs/*" element={<DocsPage />} />
                  {/* An unknown deep link lands on the root's own page rather than on
                      nothing - that is the app, and there is no page worth writing
                      that says "that URL was wrong". */}
                  <Route path="*" element={<HomeRoute />} />
                </Routes>
              </main>
              <AssistantPanel />
            </div>
          </div>
        </ConsoleProvider>
      </AssistantPanelProvider>
    </ConfirmationsProvider>
  );
}
