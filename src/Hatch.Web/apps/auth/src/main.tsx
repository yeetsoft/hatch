import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { ThemeProvider, applySharedHoliday, applySharedSeed } from '@hatch/ui';
import './theme.css';
import { App } from './App';

applySharedSeed();
applySharedHoliday();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ThemeProvider>
      <App />
    </ThemeProvider>
  </StrictMode>,
);
