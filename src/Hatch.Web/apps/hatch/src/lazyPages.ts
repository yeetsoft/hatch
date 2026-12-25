/* Every page but the board and the issue page, each loaded by its own
   dynamic import so a person downloads the code for the page they open and
   not for all of them (HA-3801). The names are the pages' own, so App.tsx's
   routes read as they always did. The board, the issue page and the route
   that picks the home page stay imported directly: they are what people open
   most, so they ride in the main script. */
import { lazy } from 'react';

export const DesignIndexPage = lazy(() => import('./design/DesignPage').then((m) => ({ default: m.DesignIndexPage })));
export const DesignPage = lazy(() => import('./design/DesignPage').then((m) => ({ default: m.DesignPage })));
export const HolidaysPage = lazy(() => import('./pages/HolidaysPage').then((m) => ({ default: m.HolidaysPage })));
export const AmbitionsPage = lazy(() => import('./pages/AmbitionsPage').then((m) => ({ default: m.AmbitionsPage })));
export const AssistantPage = lazy(() => import('./pages/AssistantPage').then((m) => ({ default: m.AssistantPage })));
export const AmbitionsPrintPage = lazy(() =>
  import('./pages/AmbitionsPrintPage').then((m) => ({
    default: m.AmbitionsPrintPage,
  })),
);
export const FlowPrintPage = lazy(() => import('./pages/FlowPrintPage').then((m) => ({ default: m.FlowPrintPage })));
export const ReadinessPrintPage = lazy(() =>
  import('./pages/ReadinessPrintPage').then((m) => ({ default: m.ReadinessPrintPage })),
);
export const ReadinessPage = lazy(() => import('./pages/ReadinessPage').then((m) => ({ default: m.ReadinessPage })));
export const AreaNextLevelsPage = lazy(() => import('./pages/AreaNextLevelsPage').then((m) => ({ default: m.AreaNextLevelsPage })));
export const ProductPage = lazy(() => import('./pages/ProductPage').then((m) => ({ default: m.ProductPage })));
export const BallotPage = lazy(() => import('./pages/BallotPage').then((m) => ({ default: m.BallotPage })));
export const PlanPage = lazy(() => import('./pages/PlanPage').then((m) => ({ default: m.PlanPage })));
export const DreamsPage = lazy(() => import('./pages/DreamsPage').then((m) => ({ default: m.DreamsPage })));
export const PitchesPage = lazy(() => import('./pages/PitchesPage').then((m) => ({ default: m.PitchesPage })));
export const ReportsPage = lazy(() => import('./pages/ReportsPage').then((m) => ({ default: m.ReportsPage })));
export const SearchPage = lazy(() => import('./pages/SearchPage').then((m) => ({ default: m.SearchPage })));
export const TimelinePage = lazy(() => import('./pages/TimelinePage').then((m) => ({ default: m.TimelinePage })));
export const CumulativeFlowPage = lazy(() =>
  import('./pages/CumulativeFlowPage').then((m) => ({
    default: m.CumulativeFlowPage,
  })),
);
export const ActivityReportPage = lazy(() =>
  import('./pages/ActivityReportPage').then((m) => ({
    default: m.ActivityReportPage,
  })),
);
export const ChangelogReportPage = lazy(() =>
  import('./pages/ChangelogReportPage').then((m) => ({
    default: m.ChangelogReportPage,
  })),
);
export const ConsumptionReportPage = lazy(() =>
  import('./pages/ConsumptionReportPage').then((m) => ({
    default: m.ConsumptionReportPage,
  })),
);
export const DecisionsOwedReportPage = lazy(() =>
  import('./pages/DecisionsOwedReportPage').then((m) => ({
    default: m.DecisionsOwedReportPage,
  })),
);
export const ReworkReportPage = lazy(() =>
  import('./pages/ReworkReportPage').then((m) => ({
    default: m.ReworkReportPage,
  })),
);
export const WipReportPage = lazy(() => import('./pages/WipReportPage').then((m) => ({ default: m.WipReportPage })));
export const TimeSplitReportPage = lazy(() =>
  import('./pages/TimeSplitReportPage').then((m) => ({
    default: m.TimeSplitReportPage,
  })),
);
export const LeaderboardPage = lazy(() =>
  import('./pages/LeaderboardPage').then((m) => ({
    default: m.LeaderboardPage,
  })),
);
export const ProjectsPage = lazy(() => import('./pages/ProjectsPage').then((m) => ({ default: m.ProjectsPage })));
export const StatusesPage = lazy(() => import('./pages/StatusesPage').then((m) => ({ default: m.StatusesPage })));
export const ProjectLadderPage = lazy(() =>
  import('./pages/ProjectLadderPage').then((m) => ({ default: m.ProjectLadderPage })),
);
export const PlaybooksPage = lazy(() => import('./pages/PlaybooksPage').then((m) => ({ default: m.PlaybooksPage })));
export const RunnersLayout = lazy(() =>
  import('./components/RunnersLayout').then((m) => ({
    default: m.RunnersLayout,
  })),
);
export const RunnersIndex = lazy(() =>
  import('./components/RunnersLayout').then((m) => ({
    default: m.RunnersIndex,
  })),
);
export const RunnerDetail = lazy(() =>
  import('./components/RunnerDetail').then((m) => ({
    default: m.RunnerDetail,
  })),
);
export const HistoryPage = lazy(() => import('./pages/HistoryPage').then((m) => ({ default: m.HistoryPage })));
export const ImportPage = lazy(() => import('./pages/ImportPage').then((m) => ({ default: m.ImportPage })));
export const DocsPage = lazy(() => import('./pages/DocsPage').then((m) => ({ default: m.DocsPage })));
export const RunnerPage = lazy(() => import('./pages/RunnerPage').then((m) => ({ default: m.RunnerPage })));
export const GoosePage = lazy(() => import('./pages/GoosePage').then((m) => ({ default: m.GoosePage })));
export const StaiffPage = lazy(() => import('./pages/StaiffPage').then((m) => ({ default: m.StaiffPage })));
export const UsersPage = lazy(() => import('./pages/UsersPage').then((m) => ({ default: m.UsersPage })));
export const ChatPage = lazy(() => import('./pages/ChatPage').then((m) => ({ default: m.ChatPage })));
export const SettingsPage = lazy(() => import('./pages/SettingsPage').then((m) => ({ default: m.SettingsPage })));
