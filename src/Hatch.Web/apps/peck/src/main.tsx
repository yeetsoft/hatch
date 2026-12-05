import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './peck.css';
import { App } from './App';
import { registerWorker } from './lib/registerWorker';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);

registerWorker({
  production: import.meta.env.PROD,
  base: import.meta.env.BASE_URL,
  workers: navigator.serviceWorker,
  page: window,
});
