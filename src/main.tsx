import { StrictMode, useState } from 'react';
import { createRoot } from 'react-dom/client';
import Dialer from './components/Dialer';
import './demo.css';

const root = document.getElementById('root');

function Demo() {
  const [open, setOpen] = useState(true);

  return (
    <>
      <main className="demo-shell">
        <div id="demo-dialer-panel" className="demo-dialer" hidden={!open}>
          <Dialer title="MyCarSafe" subtitle="Componi il numero e chiama con 3CX" />
        </div>
      </main>

      <button
        type="button"
        className={open ? 'demo-launcher demo-launcher--active' : 'demo-launcher'}
        title={open ? 'Chiudi il dialer' : 'Apri il dialer'}
        aria-label={open ? 'Chiudi il dialer' : 'Apri il dialer'}
        aria-controls="demo-dialer-panel"
        aria-expanded={open}
        onClick={() => setOpen((value) => !value)}
      >
        {open ? <CloseIcon /> : <PhoneIcon />}
      </button>
    </>
  );
}

function PhoneIcon() {
  return (
    <svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
      <path d="M6.62 10.79a15.05 15.05 0 0 0 6.59 6.59l2.2-2.2a1 1 0 0 1 1.02-.24c1.12.37 2.33.57 3.57.57a1 1 0 0 1 1 1V20a1 1 0 0 1-1 1C10.61 21 3 13.39 3 4a1 1 0 0 1 1-1h3.5a1 1 0 0 1 1 1c0 1.24.2 2.45.57 3.57a1 1 0 0 1-.25 1.02l-2.2 2.2Z" />
    </svg>
  );
}

function CloseIcon() {
  return (
    <svg viewBox="0 0 24 24" fill="none" aria-hidden="true">
      <path
        d="M6 6l12 12M18 6L6 18"
        stroke="currentColor"
        strokeWidth="2.2"
        strokeLinecap="round"
      />
    </svg>
  );
}

if (root) {
  createRoot(root).render(
    <StrictMode>
      <Demo />
    </StrictMode>,
  );
}
