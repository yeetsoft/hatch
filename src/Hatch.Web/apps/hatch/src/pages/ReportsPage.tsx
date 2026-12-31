import { Link } from 'react-router-dom';
import { Card, PageHeader, Text } from '@hatch/ui';

/** Every report there is, and the question each one answers. A new report is
    one more entry here, plus the route it points at. */
const REPORTS: { to: string; title: string; answers: string }[] = [
  {
    to: '/reports/timeline',
    title: 'Timeline',
    answers: 'When each epic, and each work ticket with children, was in flight, and how long its work sat in each column.',
  },
  {
    to: '/reports/cumulative-flow',
    title: 'Cumulative flow',
    answers: 'How much work sat in each column over time, and where it is piling up.',
  },
  {
    to: '/reports/changelog',
    title: 'Changelog',
    answers: 'What landed in each day, week or month, at the level a stakeholder reads.',
  },
  {
    to: '/reports/consumption',
    title: 'Consumption',
    answers: 'What each epic, and each work ticket with children, consumed - tokens, notional dollars and runner time - and how that is trending.',
  },
  {
    to: '/reports/activity',
    title: 'Activity',
    answers: 'What one person or key did, issue by issue, over a range.',
  },
  {
    to: '/reports/rework',
    title: 'Rework',
    answers: 'How much work came back, per project, beside the window before.',
  },
  {
    to: '/reports/decisions',
    title: 'Decisions owed',
    answers: 'How many decisions waited on a person, how long the oldest waited, and who answered.',
  },
  {
    to: '/reports/wip',
    title: 'WIP',
    answers: 'How full each slice was, how much was exempt, and how many runners sat idle.',
  },
  {
    to: '/reports/time-split',
    title: 'Where the time went',
    answers: "How finished tickets' time split between work and each kind of waiting.",
  },
];

/** The front door to the Reports area: a card per report, each a link in. */
export function ReportsPage() {
  return (
    <div className="hatch-page">
      <PageHeader title="Reports" description="Questions the board can answer about its own history." />

      {REPORTS.map((report) => (
        <Card key={report.to}>
          <Link to={report.to} className="hatch-plan-title">
            {report.title}
          </Link>
          <Text tone="muted">{report.answers}</Text>
        </Card>
      ))}
    </div>
  );
}
