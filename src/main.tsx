import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import Workspace from './components/Workspace';

const root = document.getElementById('root');

if (root) {
  createRoot(root).render(
    <StrictMode>
      <Workspace />
    </StrictMode>,
  );
}
