import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import '@hatch/ui/liftGuard.css';
import './peck.css';
import { App } from './App';
import { ClientReportPrintPage } from './components/ClientReportPrintPage';
import { keep } from './keep';
import { heldStore, replayHeld } from './lib/heldChoice';
import { takeOverAtOpen } from './lib/newVersion';
import { registerWorker } from './lib/registerWorker';

/** The printer opens this one page with no keep and no worker: a browser with nobody signed in. */
const PRINT_CLIENT_REPORT = '/peck/print/client-report';

if (location.pathname === PRINT_CLIENT_REPORT) {
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <ClientReportPrintPage />
    </StrictMode>,
  );
} else {
  const production = import.meta.env.PROD;
  const base = import.meta.env.BASE_URL;
  const reload = () => location.reload();

  // Once, and outside React, so StrictMode cannot start it twice.
  keep.start(window);

  // A Sort choice a reload cut off inside its Undo window is sent now, whichever page this opens on (HA-3371).
  void replayHeld(heldStore(), (change) => keep.change(change));

  // A version already waiting takes over before the first screen, which is then
  // not drawn: the page is about to be loaded again.
  void takeOverAtOpen({ production, base, workers: navigator.serviceWorker, reload }).then((opened) => {
    if (opened === 'reloading') return;

    createRoot(document.getElementById('root')!).render(
      <StrictMode>
        <App />
      </StrictMode>,
    );

    registerWorker({
      production,
      base,
      workers: navigator.serviceWorker,
      page: window,
      loaded: document.readyState === 'complete',
      version: { document, reload },
    });
  });
}
