import { useCallback } from 'react';
import { EmptyState, PageHeader } from '@hatch/ui';
import { getWipReport } from '../api/client';
import { ReportWindowControls } from '../components/ReportWindowControls';
import { WipReportChart } from '../components/WipReportChart';
import { shortDay } from '../lib/ambitionReport';
import { makeScale } from '../lib/timeline';
import { useLoaded } from '../lib/useLoaded';
import { useReportWindow } from '../lib/useReportWindow';
import { isEmpty } from '../lib/wipReport';
import type { ReportWindow } from '../lib/reportWindow';
import type { WipReport } from '../types';

interface BodyProps {
  answer: WipReport;
  offsetMinutes: number;
  now: Date;
  locale?: string;
  onFrame: (window: ReportWindow) => void;
}

/**
 * What the page shows once the answer is in: a block per slice, on the
 * window the answer itself resolved to - not the one asked for, which a
 * brush may have already moved past by the time this draws. No slice at
 * all is its own sentence and nothing else.
 *
 * Pure of the load and of the URL, so a test can render it from props - there
 * is no DOM runner to drive `useLoaded`.
 */
export function WipReportBody({ answer, offsetMinutes, now, locale, onFrame }: BodyProps) {
  if (isEmpty(answer)) return <EmptyState message="No WIP slices are set." />;

  const scale = makeScale(answer.from, answer.to);

  return (
    <>
      <p className="text-muted">
        {shortDay(new Date(answer.from), now)} to {shortDay(new Date(answer.to), now)}.
      </p>

      <WipReportChart report={answer} scale={scale} offsetMinutes={offsetMinutes} locale={locale} onFrame={onFrame} />

      <p className="text-muted">The limits and columns shown are today&rsquo;s, not the window&rsquo;s own.</p>
    </>
  );
}

/**
 * How full each WIP slice was, how much was parked, and how many runners sat
 * idle, over a window.
 *
 * House-wide: no project narrows it, and there is no Projects control - the
 * window comes off the URL's `from` and `to`, or a `range` shorthand, and
 * falls back to the last seven days; the controls and the chart's own brush
 * both write those.
 */
export function WipReportPage() {
  const { from, to, now, offsetMinutes, move } = useReportWindow(7);

  const load = useCallback(() => getWipReport({ from, to }), [from, to]);
  const { data, error } = useLoaded<WipReport>(load);

  if (error && !data) return <p className="text-danger">{error}</p>;
  if (!data) return <p className="text-muted">Loading…</p>;

  return (
    <div className="hatch-page">
      <PageHeader
        title="WIP"
        description="How full each slice was, how much was parked, and how many runners sat idle."
        className="hatch-timeline-header"
        actions={
          <ReportWindowControls
            defaultPreset="1w"
            window={{ from, to }}
            now={new Date()}
            offsetMinutes={offsetMinutes}
            onMove={move}
          />
        }
      />

      {error && <p className="text-danger">{error}</p>}

      <WipReportBody answer={data} offsetMinutes={offsetMinutes} now={now} onFrame={move} />
    </div>
  );
}
