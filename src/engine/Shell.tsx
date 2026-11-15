import { type FormEvent, type ReactNode, useEffect, useState } from 'react';
import { listInsurances } from './api';
import { PromptCard } from './PromptCard';
import { navigate, useRoute } from './routing';
import { useEngineStore } from './store';
import type { Insurance } from './types';

type Props = {
  children: ReactNode;
};

export function Shell({ children }: Props) {
  const me = useEngineStore((s) => s.me);
  const telephony = useEngineStore((s) => s.telephony);
  const socketStatus = useEngineStore((s) => s.socketStatus);
  const error = useEngineStore((s) => s.error);
  const routingAlert = useEngineStore((s) => s.routingAlert);
  const incomingCall = useEngineStore((s) => s.incomingCall);
  const outboundCall = useEngineStore((s) => s.outboundCall);
  const theme = useEngineStore((s) => s.theme);
  const toggleTheme = useEngineStore((s) => s.toggleTheme);
  const clearError = useEngineStore((s) => s.clearError);
  const dismissAlert = useEngineStore((s) => s.dismissAlert);
  const changeCompany = useEngineStore((s) => s.changeCompany);
  const changeExtension = useEngineStore((s) => s.changeExtension);
  const signOut = useEngineStore((s) => s.signOut);
  const route = useRoute();

  const [editingExtension, setEditingExtension] = useState(false);
  const [extensionDraft, setExtensionDraft] = useState(me?.extension ?? '');
  const [insurances, setInsurances] = useState<Insurance[]>([]);

  useEffect(() => {
    let active = true;
    listInsurances()
      .then((items) => {
        if (active) {
          setInsurances(items);
        }
      })
      .catch(() => {
        // The current company remains selectable from the local profile.
      });
    return () => {
      active = false;
    };
  }, []);

  if (!me) {
    return null;
  }

  const busy = incomingCall !== null || outboundCall !== null;

  const telephonyLabel = !telephony
    ? '3CX…'
    : !telephony.enabled
      ? '3CX non configurato'
      : telephony.connected
        ? '3CX connesso'
        : '3CX non connesso';
  const telephonyClass = telephony?.connected ? 'is-on' : telephony?.enabled ? 'is-off' : 'is-idle';

  async function handleExtensionSubmit(event: FormEvent) {
    event.preventDefault();
    if (!extensionDraft.trim()) {
      return;
    }
    await changeExtension(extensionDraft.trim());
    setEditingExtension(false);
  }

  async function handleCompanyChange(insuranceCode: string) {
    if (!insuranceCode || insuranceCode === me?.insurance.code) {
      return;
    }
    await changeCompany(insuranceCode);
    navigate({ name: 'cases' });
  }

  return (
    <div className="cc-app">
      <header className="cc-topbar">
        <div className="cc-brand">
          <span className="cc-brand-mark">MCS</span>
          <div>
            <strong>MyCarSafe · Call Center</strong>
            <small>
              {me.insurance.name} · {me.displayName}
            </small>
          </div>
        </div>

        <nav className="cc-nav">
          <a className={route.name === 'cases' || route.name === 'case' ? 'is-active' : ''} href="#/">
            Pratiche
          </a>
          <a className={route.name === 'calls' ? 'is-active' : ''} href="#/calls">
            Chiamate
          </a>
        </nav>

        <div className="cc-session">
          <label className="cc-company-select" title="Compagnia attiva">
            <span className="cc-pill">Compagnia</span>
            <select
              aria-label="Compagnia attiva"
              value={me.insurance.code}
              disabled={busy || insurances.length === 0}
              onChange={(event) => void handleCompanyChange(event.target.value)}
            >
              {(insurances.length > 0 ? insurances : [me.insurance]).map((insurance) => (
                <option key={insurance.code} value={insurance.code}>
                  {insurance.code}
                </option>
              ))}
            </select>
          </label>
          <span
            className={`cc-telephony ${telephonyClass}`}
            title={telephony?.lastError ?? (socketStatus === 'open' ? '' : 'Realtime non connesso')}
          >
            <span className="cc-dot" />
            {telephonyLabel}
          </span>
          {busy ? (
            <span className="cc-busy-pill" title="Azioni disabilitate fino a fine chiamata">
              In chiamata
            </span>
          ) : null}
          <span className="cc-pill">Interno</span>
          {editingExtension ? (
            <form className="cc-inline-form" onSubmit={handleExtensionSubmit}>
              <input
                inputMode="numeric"
                value={extensionDraft}
                onChange={(event) => setExtensionDraft(event.target.value)}
                autoFocus
              />
              <button type="submit">Salva</button>
              <button type="button" onClick={() => setEditingExtension(false)}>
                Annulla
              </button>
            </form>
          ) : (
            <>
              <strong className="cc-extension">{me.extension ?? '—'}</strong>
              <button
                type="button"
                className="cc-link"
                disabled={busy}
                onClick={() => {
                  setExtensionDraft(me.extension ?? '');
                  setEditingExtension(true);
                }}
              >
                Cambia
              </button>
            </>
          )}
          <button type="button" className="cc-link" onClick={toggleTheme}>
            {theme === 'darcula' ? 'Chiaro' : 'Darcula'}
          </button>
          <button type="button" className="cc-link" onClick={signOut}>
            Esci
          </button>
        </div>
      </header>

      <main className="cc-main">
        {error ? (
          <div className="cc-alert" role="alert">
            <span>{error}</span>
            <button type="button" className="cc-link" onClick={clearError}>
              Chiudi
            </button>
          </div>
        ) : null}

        {routingAlert ? (
          <div className="cc-alert cc-alert-warn" role="alert">
            <span>
              <strong>{routingAlert.reason}</strong> —{' '}
              {routingAlert.detail || 'Chiamata non instradata.'}
              {routingAlert.phone ? ` (${routingAlert.phone})` : ''}
            </span>
            <button type="button" className="cc-link" onClick={dismissAlert}>
              Chiudi
            </button>
          </div>
        ) : null}

        {children}
      </main>

      <PromptCard />

    </div>
  );
}
