import { useEffect, useRef } from 'react';
import { Navigate, Route, Routes, matchPath, useLocation } from 'react-router-dom';
import { TopBar } from '@hatch/ui';
import './App.css';
import { AssistantPanel, AssistantPanelProvider } from './components/AssistantPanel';
import { AttentionProvider } from './components/AttentionProvider';
import { BarFoldProvider } from './components/BarFoldProvider';
import { ConfirmationsProvider } from './components/Confirmations';
import { ConsoleProvider } from './components/ConsoleProvider';
import { GearBarRows } from './components/GearBarRows';
import { GearRows } from './components/GearRows';
import { NavAttention } from './components/NavAttention';
import { NewerHatchNotice } from './components/NewerHatchNotice';
import { NewIssueButton } from './components/NewIssueButton';
import { NavUtilization } from './components/NavUtilization';
import { PeckEntry } from './components/PeckEntry';
import { PrimaryNav } from './components/PrimaryNav';
import { PullToRefresh } from './components/PullToRefresh';
import { FrameGateProvider } from './components/FrameGateProvider';
import { UtilizationProvider } from './components/UtilizationProvider';
import { ScopeControl } from './components/ScopeControl';
import { DesignIndexPage, DesignPage } from './design/DesignPage';
import { HomeRoute } from './pages/HomeRoute';
import { AmbitionsPage } from './pages/AmbitionsPage';
import { AssistantPage } from './pages/AssistantPage';
import { AmbitionsPrintPage } from './pages/AmbitionsPrintPage';
import { FlowPrintPage } from './pages/FlowPrintPage';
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
import { ClockedInProvider, useClockedIn } from './lib/useClockedIn';
import { UnseenRepliesProvider } from './lib/useUnseenReplies';
import { scopedPath, scopeTitle } from './lib/scope';
import { usePageTitle, PageTitleProvider } from './lib/usePageTitle';
import { ScopeProvider, useScope } from './lib/useScope';
import { HOME, homeLabel, isHomeCurrent } from './lib/nav';
import { attentionDotTone, attentionLabel, attentionTone } from './lib/attention';
import { useAttentionContext } from './lib/useAttentionContext';
import { useBarFold } from './lib/useBarFold';
import { useBarMeter } from './lib/useBarMeter';
import { useHasBattery } from './lib/useUtilizationContext';
import { useCoarsePointer, usePhone } from './lib/viewport';
import { usePullToRefresh } from './lib/usePullToRefresh';

/** The old Bulk edit address: bulk edit is done from Search now, so this opens
    it there - in place of its own history entry, so Back does not return here. */
function BulkRedirect() {
  const { search } = useLocation();
  return <Navigate to={bulkRedirectPath(search)} replace />;
}

export function App() {
  const { pathname } = useLocation();

  /* The progress report on paper and the flow charts' print view are drawn
     alone: above every provider the shell is made of, so none of what they read
     is asked for, and with no chrome. Neither is a <Route> below, since neither
     is ever drawn inside the shell. */
  if (matchPath('/ambitions/print', pathname)) return <AmbitionsPrintPage />;
  if (matchPath('/flow/print', pathname)) return <FlowPrintPage />;

  return (
    <FrameGateProvider>
      <MeProvider>
        <PeckProvider>
          <ClockedInProvider>
            <UnseenRepliesProvider>
              <AttentionProvider>
                <UtilizationProvider>
                  <BarFoldProvider>
                    <ScopeProvider>
                      <PageTitleProvider>
                        <AppShell />
                      </PageTitleProvider>
                    </ScopeProvider>
                  </BarFoldProvider>
                </UtilizationProvider>
              </AttentionProvider>
            </UnseenRepliesProvider>
          </ClockedInProvider>
        </PeckProvider>
      </MeProvider>
    </FrameGateProvider>
  );
}

function AppShell() {
  const { me } = useMe();
  const phone = usePhone();
  const coarse = useCoarsePointer();
  const peck = usePeck();
  const clockedIn = useClockedIn() !== null;
  const battery = useHasBattery();
  const app = useRef<HTMLDivElement>(null);
  const location = useLocation();
  const pull = usePullToRefresh();
  const { attention } = useAttentionContext();
  const { step, head, cluster, scopeCompact, batterySquare, attentionSmall, robotFolded } = useBarFold();
  /* While the robot is folded into the gear, the gear carries its dot and its
     sentence, so what waits is not lost with the button. */
  const waitingTone = robotFolded ? attentionDotTone(attention) : null;
  const menuBadge = waitingTone ? { tone: waitingTone, note: attentionLabel(attention) } : undefined;
  // ScopeProvider has already loaded the project list; a second useProjects()
  // here would be a second fetch.
  const { keys, allProjects, setScope, applyProject } = useScope();

  const { title: pageTitle } = usePageTitle();

  /* What the bar holds: a change here makes what was learned about each fold
     step's width stale (lib/useBarMeter.ts). */
  useBarMeter(
    app,
    [
      phone,
      coarse,
      peck,
      clockedIn,
      battery,
      keys.join(','),
      allProjects.map((project) => `${project.key}:${project.priority}`).join(','),
      attentionTone(attention),
      (attention?.reviews.length ?? 0) > 0,
      (attention?.questions.length ?? 0) > 0,
      (attention?.exhaustedRunners?.length ?? 0) > 0,
      (attention?.trunkBuilds?.length ?? 0) > 0,
      (attention?.deadlocked?.length ?? 0) > 0,
    ].join('|'),
  );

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
          <div className="hatch-app" ref={app} data-bar-step={step}>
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
              /* One row at every width, folded as far as it must be (lib/barFold.ts).
                 What folds is absent rather than hidden by CSS - it must not sit
                 in the tab order when it is reached from the menu button or the
                 gear instead. */
              leading={
                <>
                  {/* The false keeps what follows in its place, so the nav and the
                      scope control stay mounted while Peck folds away and back. */}
                  {!head && <PeckEntry />}
                  <PrimaryNav tone="accent" />
                  <ScopeControl
                    compact={scopeCompact}
                    cluster={cluster}
                    projects={allProjects}
                    keys={keys}
                    onChange={setScope}
                    onApply={applyProject}
                  />
                </>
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
                  <NavUtilization compact={batterySquare} />
                  {/* Last, at the right end of the bar: whether the loop is
                      waiting on a person. Unlike the one above it this always draws
                      something - "nothing is waiting" is an answer, and it is the
                      one it gives most of the time. */}
                  <NavAttention compact={attentionSmall} />
                </>
              }
              menu={<GearRows />}
              menuTop={<GearBarRows />}
              menuBadge={menuBadge}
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
