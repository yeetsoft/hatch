import { createRoot } from 'react-dom/client';
import { holdLookOff } from '@hatch/ui/holiday';
import { installDemoBackend } from './backend/install';
import { DemoBanner } from './DemoBanner';
import { siteHomeFrom } from './siteHome';
import { watchInertLinks } from './links';
import { restoreDemoPath } from './deepLink';
import './demo.css';

// The backend first, so `fetch` is replaced before the app's first request;
// the app is imported after, and starts itself.
installDemoBackend();

const base = import.meta.env.BASE_URL;

// A link to a page inside the demo arrives through the site's 404 page as
// `?demo-path=`; put the address back before the router, mounted by the import
// below, reads it.
restoreDemoPath(location, history, base);

createRoot(document.getElementById('demo-banner')!).render(<DemoBanner home={siteHomeFrom(base)} />);

// The demo wears no holiday look: held before the app applies one, and never released.
holdLookOff();

void import('../main').then(() => {
  watchInertLinks(document.body, base);
});
