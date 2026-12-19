import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import '@fontsource/inter/latin-400.css';
import '@fontsource/inter/latin-500.css';
import '@fontsource/inter/latin-600.css';
import '@fontsource/inter/latin-700.css';
import '@fontsource/inter/latin-800.css';
import '@fontsource/jetbrains-mono/latin-400.css';
import '@fontsource/jetbrains-mono/latin-500.css';
import '@fontsource/jetbrains-mono/latin-600.css';
import '@fontsource/jetbrains-mono/latin-700.css';
import './i18n';
import { EngineApp } from './app/EngineApp';
import { readBooleanPreference } from './app/preferences';

// Apply the persisted motion preference before the first render so users who
// disabled interface animations never see a transition frame on reload.
document.documentElement.dataset.animations = readBooleanPreference('animations', true)
  ? 'on'
  : 'off';

const root = document.getElementById('root');

if (root) {
  createRoot(root).render(
    <StrictMode>
      <EngineApp />
    </StrictMode>,
  );
}
