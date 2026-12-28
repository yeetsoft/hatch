import { Navigate, useLocation } from 'react-router-dom';

/** The old Readiness address: the screen is called Portfolio now and lives at
    `/portfolio`, so a saved link or a link the server wrote lands on the same
    view with its query and hash kept - in place of its own history entry, so
    Back does not return here. */
export function ReadinessRedirect() {
  const { search, hash } = useLocation();
  return <Navigate to={{ pathname: '/portfolio', search, hash }} replace />;
}
