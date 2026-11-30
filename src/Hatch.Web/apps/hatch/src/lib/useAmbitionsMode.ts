import { useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { reportView, withView, type AmbitionsMode } from './ambitionReport';
import { scopeSearch } from './scope';

/**
 * The mode the Ambitions page's address names, and the press that changes it.
 *
 * A change of mode is a new history entry, so Back returns to the mode before.
 * A press that only tidies the address - Steer on a `view` this page does not
 * know - replaces the entry, and a press that changes nothing does nothing.
 * The search is written by `scopeSearch`, so the scope keeps its commas.
 */
export function useAmbitionsMode() {
  const [params] = useSearchParams();
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const mode = reportView(params);

  const choose = (next: AmbitionsMode) => {
    const search = scopeSearch(withView(params, next));
    if (search === scopeSearch(params)) return;
    navigate({ pathname, search }, { replace: next === mode });
  };

  return [mode, choose] as const;
}
