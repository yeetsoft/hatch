import { createRoot } from 'react-dom/client';
import { installDemoBackend } from './backend/install';
import { DemoBanner } from './DemoBanner';
import { siteHomeFrom } from './siteHome';
import { watchInertLinks } from './links';
import './demo.css';

// The backend first, so `fetch` is replaced before the app's first request;
// the app is imported after, and starts itself.
installDemoBackend();

const base = import.meta.env.BASE_URL;

createRoot(document.getElementById('demo-banner')!).render(<DemoBanner home={siteHomeFrom(base)} />);

void import('../main').then(() => {
  watchInertLinks(document.body, base);
});
