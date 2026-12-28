import { Navigate, useLocation } from 'react-router-dom';
import { pitchesRedirect } from './steerProposals';

/** The old Pitches address: proposals are decided on Portfolio now, so a saved
    link or a link the server wrote lands on the matching place there - in place
    of its own history entry, so Back does not return here. */
export function PitchesRedirect() {
  const { search, hash } = useLocation();
  return <Navigate to={{ pathname: '/portfolio', search: pitchesRedirect(search), hash }} replace />;
}
