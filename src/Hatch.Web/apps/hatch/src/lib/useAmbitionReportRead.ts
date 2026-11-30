import { useCallback } from 'react';
import { getAmbitionReport } from '../api/client';
import { useLoaded } from './useLoaded';
import { useScope } from './useScope';
import type { AmbitionReport } from '../types';

/** A report with what it was read for, so one read for another scope or period
    is never drawn under this one. */
interface ReportRead {
  report: AmbitionReport;
  readKey: string;
}

/**
 * The progress report's one read of `GET /api/ambitions/report`, for the tab's
 * scope and the period from `periodFrom` (null for since each ambition
 * started). Report mode and its print view both read through here, so they ask
 * for the same thing. `report` is null until the read for what is in force has
 * landed, and `error` says why it never did.
 */
export function useAmbitionReportRead(periodFrom: Date | null) {
  const scope = useScope();

  const from = periodFrom?.toISOString() ?? 'start';
  /* The scope in force and the period, as one string: `scope.ids` is empty until
     the provider's own project list lands, so a read made before that would be
     unscoped, and this is what tells the two apart. */
  const readKey = `${scope.isScoped ? scope.keys.join(',') : ''}|${from}`;

  const load = useCallback(async (): Promise<ReportRead | null> => {
    if (!scope.loaded) return null;

    return { report: await getAmbitionReport(scope.isScoped ? scope.ids : undefined, from), readKey };
  }, [scope.loaded, scope.isScoped, scope.ids, from, readKey]);

  const { data, error, reload } = useLoaded<ReportRead | null>(load);
  const current = data !== null && data.readKey === readKey;

  return { report: current ? data.report : null, error: current ? null : error, reload };
}
