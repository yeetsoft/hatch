import { Suspense, useEffect, useRef } from 'react';
import { Navigate, Route, Routes, matchPath, useLocation } from 'react-router-dom';
import { TopBar } from '@hatch/ui';
import './App.css';
import { AssistantPanel, AssistantPanelProvider } from './components/AssistantPanel';
import { AttentionProvider } from './components/AttentionProvider';
import { BarFoldProvider } from './components/BarFoldProvider';
import { ConfirmationsProvider } from './components/Confirmations';
import { ConsoleProvider } from './components/ConsoleProvider';
import { ErrorBoundary } from './components/ErrorBoundary';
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
import { HomeRoute } from './pages/HomeRoute';
import { BoardPage } from './pages/BoardPage';
import { bulkRedirectPath } from './lib/search';
import { PitchesRedirect } from './lib/pitchesRedirect';
import { ReadinessRedirect } from './lib/readinessRedirect';
import { IssueRoute } from './pages/IssueRoute';
import {
  DesignIndexPage,
  DesignPage,
  HolidaysPage,
  AmbitionsPage,
  AssistantPage,
  AmbitionsPrintPage,
  FlowPrintPage,
  ReadinessPage,
  ProductPage,
  AreaNextLevelsPage,
  ReadinessPrintPage,
  BallotPage,
  PlanPage,
  DreamsPage,
  ReportsPage,
  SearchPage,
  TimelinePage,
  CumulativeFlowPage,
  ActivityReportPage,
  ChangelogReportPage,
  ConsumptionReportPage,
  DecisionsOwedReportPage,
  ReworkReportPage,
  WipReportPage,
  TimeSplitReportPage,
  LeaderboardPage,
  ProjectsPage,
  StatusesPage,
  PlaybooksPage,
  ProjectLadderPage,
  RunnersLayout,
  RunnersIndex,
  RunnerDetail,
  HistoryPage,
  ImportPage,
  DocsPage,
  RunnerPage,
  GoosePage,
  StaiffPage,
  UsersPage,
  ChatPage,
  SettingsPage,
} from './lazyPages';
import { appHref } from './lib/basename';
import { MeProvider, useMe } from './lib/useMe';
import { PeckProvider, usePeck } from './lib/usePeck';
import { useHolidaysRead } from './lib/useHolidaysRead';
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

const PAGE_DID_NOT_LOAD = (
  <p className="hatch-crash-note" role="alert">
    This page did not load. Reload to try again.
  </p>
);

export function App() {
  const { pathname } = useLocation();

  /* The progress report on paper, the readiness file and the flow charts' print
     view are drawn alone: above every provider the shell is made of, so none of
     what they read is asked for, and with no chrome. None is a <Route> below,
     since none is ever drawn inside the shell. */
  if (matchPath('/ambitions/print', pathname))
    return (
      <Suspense fallback={null}>
        <AmbitionsPrintPage />
      </Suspense>
    );
  if (matchPath('/readiness/print', pathname))
    return (
      <Suspense fallback={null}>
        <ReadinessPrintPage />
      </Suspense>
    );
  if (matchPath('/flow/print', pathname))
    return (
      <Suspense fallback={null}>
        <FlowPrintPage />
      </Suspense>
    );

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
  useHolidaysRead();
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
                 Ambitions or Portfolio as their home screen on Settings. */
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
                {/* A page's code is fetched when its route is first opened. The shell
                    stays drawn while it loads, and a chunk that will not load (a
                    deploy replaced it - lib/deployReload.ts has already reloaded
                    once) shows a line inside the page, never "Hatch crashed". */}
                <ErrorBoundary resetKey={location.pathname} fallback={PAGE_DID_NOT_LOAD}>
                  <Suspense
                    fallback={
                      <p className="text-muted" role="status">
                        Loading…
                      </p>
                    }
                  >
                    <Routes>
                      <Route path="/" element={<HomeRoute />} />
                      <Route path="/board" element={<BoardPage />} />
                      <Route path="/ballot" element={<BallotPage />} />
                      <Route path="/plan" element={<PlanPage />} />
                      <Route path="/ambitions" element={<AmbitionsPage />} />
                      <Route path="/portfolio" element={<ReadinessPage />} />
                      <Route path="/readiness" element={<ReadinessRedirect />} />
                      <Route path="/readiness/products/:id" element={<ProductPage />} />
                      <Route path="/readiness/products/:id/next-levels" element={<AreaNextLevelsPage />} />
                      <Route path="/dreams" element={<DreamsPage />} />
                      <Route path="/pitches" element={<PitchesRedirect />} />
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
                      <Route path="/projects/:id/ladder" element={<ProjectLadderPage />} />
                      <Route path="/statuses" element={<StatusesPage />} />
                      <Route path="/playbooks" element={<PlaybooksPage />} />
                      <Route path="/design" element={<DesignIndexPage />} />
                      <Route path="/design/:slug" element={<DesignPage />} />
                      <Route path="/holidays" element={<HolidaysPage />} />
                      <Route path="/runners" element={<RunnersLayout />}>
                        <Route index element={<RunnersIndex />} />
                        <Route path=":name" element={<RunnerDetail />} />
                      </Route>
                      <Route path="/goose" element={<GoosePage />} />
                      <Route path="/staiff" element={<StaiffPage />} />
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
                  </Suspense>
                </ErrorBoundary>
              </main>
              <AssistantPanel />
            </div>
          </div>
        </ConsoleProvider>
      </AssistantPanelProvider>
    </ConfirmationsProvider>
  );
}
