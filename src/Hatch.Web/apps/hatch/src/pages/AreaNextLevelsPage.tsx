import { useCallback } from 'react';
import { Link, useParams } from 'react-router-dom';
import { Button, PageHeader } from '@hatch/ui';
import { getAreaPage } from '../api/client';
import { AreaNextLevels } from '../components/AreaNextLevels';
import { ScopeGate } from '../components/ScopeGate';
import { HttpError } from '../lib/errors';
import { idInPath, productPagePath } from '../lib/productPage';
import { labelOf, levelsOf } from '../lib/readinessLadder';
import { mayShape } from '../lib/readinessShaping';
import { useLoaded } from '../lib/useLoaded';
import { useMe } from '../lib/useMe';
import { useScope } from '../lib/useScope';
import type { ReadinessAreaPage } from '../types';
import { NothingHere } from './ProductPage';

/** One area's next levels at their own address: what a session drafted for it, to keep, edit or drop, and the ask for
    them. It reads what the area's own page reads. */
export function AreaNextLevelsPage() {
  const id = idInPath(useParams().id);
  return (
    <ScopeGate>
      {/* Keyed on the area, so one area's read is never drawn under another's address. */}
      <Content key={id ?? 'none'} id={id} />
    </ScopeGate>
  );
}

interface Read {
  page: ReadinessAreaPage | null;
}

function Content({ id }: { id: number | undefined }) {
  const scope = useScope();
  const { me } = useMe();
  const scopeKeys = scope.isScoped ? scope.keys : [];

  const load = useCallback(async (): Promise<Read | null> => {
    if (!scope.loaded) return null;
    if (id === undefined) return { page: null };
    try {
      return { page: await getAreaPage(id) };
    } catch (e) {
      if (e instanceof HttpError && e.status === 404) return { page: null };
      throw e;
    }
  }, [scope.loaded, id]);

  const { data, error, reload } = useLoaded<Read | null>(load);

  if (error !== null && !data) {
    return (
      <div className="hatch-page">
        <div role="alert">
          <p className="text-danger">The page could not be read: {error}</p>
          <Button onClick={reload}>Try again</Button>
        </div>
      </div>
    );
  }
  if (!data || !scope.loaded) return <p className="text-muted">Loading…</p>;

  const { page } = data;
  if (page === null || (scope.isScoped && !scope.ids.includes(page.project.id))) return <NothingHere scopeKeys={scopeKeys} />;

  const { area, project, path } = page;

  return (
    <div className="hatch-page hatch-product-page">
      <p className="hatch-product-page__back">
        <Link className="hatch-readiness-link" to={productPagePath(area.id, scopeKeys)}>
          Back to {area.name}
        </Link>
      </p>
      <PageHeader title={`${area.name} - next levels`} description={[project.name, ...path].join(' › ')} />
      <AreaNextLevels
        area={area}
        project={project}
        levels={levelsOf(page.levels, project.ladder)}
        label={labelOf(project.ladder)}
        scopeKeys={scopeKeys}
        canShape={mayShape(me)}
        onChanged={reload}
      />
    </div>
  );
}
