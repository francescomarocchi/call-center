import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './i18n';
import { EngineApp } from './engine/EngineApp';

const root = document.getElementById('root');

if (root) {
  createRoot(root).render(
    <StrictMode>
      <EngineApp />
    </StrictMode>,
  );
}
