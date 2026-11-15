import { type FormEvent, type ReactNode, useState } from 'react';
import { PromptCard } from './PromptCard';
import { navigate, useRoute } from './routing';
import { useEngineStore } from './store';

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
  const dismissIncoming = useEngineStore((s) => s.dismissIncoming);
  const dismissOutbound = useEngineStore((s) => s.dismissOutbound);
  const changeExtension = useEngineStore((s) => s.changeExtension);
  const signOut = useEngineStore((s) => s.signOut);
  const route = useRoute();

  const [editingExtension, setEditingExtension] = useState(false);
  const [extensionDraft, setExtensionDraft] = useState(me?.extension ?? '');

  if (!me) {
    return null;
  }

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

  function openCase(caseId: number | null) {
    if (caseId) {
      navigate({ name: 'case', id: caseId });
    }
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
          <span
            className={`cc-telephony ${telephonyClass}`}
            title={telephony?.lastError ?? (socketStatus === 'open' ? '' : 'Realtime non connesso')}
          >
            <span className="cc-dot" />
            {telephonyLabel}
          </span>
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

      {incomingCall ? (
        <aside className="cc-incoming" role="status" aria-live="polite">
          <div className="cc-incoming-top">
            <span className="cc-incoming-label">
              <span className="cc-dot cc-dot-pulse" /> Chiamata in arrivo
            </span>
            <span className="cc-badge cc-badge-info">{incomingCall.status}</span>
          </div>

          <strong className="cc-incoming-name">{incomingCall.callerName}</strong>
          <a className="cc-phone cc-phone-lg" href={`tel:${incomingCall.phone}`}>
            {incomingCall.phone}
          </a>

          <div className="cc-incoming-case">
            {incomingCall.externalRef ?? (incomingCall.caseId ? `#${incomingCall.caseId}` : 'Nessuna pratica')}
            {incomingCall.lastName
              ? ` · ${incomingCall.lastName} ${incomingCall.firstName ?? ''}`.trimEnd()
              : ''}
            {incomingCall.taxCode ? ` · ${incomingCall.taxCode}` : ''}
          </div>

          <p className="cc-incoming-hint">
            Rispondi sull’interno <strong>{incomingCall.extension}</strong> dal telefono o
            dall’app 3CX.
          </p>

          <div className="cc-incoming-actions">
            {incomingCall.caseId ? (
              <button
                type="button"
                className="cc-primary cc-small"
                onClick={() => openCase(incomingCall.caseId)}
              >
                Apri pratica
              </button>
            ) : null}
            <button type="button" className="cc-secondary cc-small" onClick={dismissIncoming}>
              Chiudi
            </button>
          </div>
        </aside>
      ) : null}

      <PromptCard />

      {outboundCall ? (
        <aside className="cc-incoming cc-outbound" role="status" aria-live="polite">
          <div className="cc-incoming-top">
            <span className="cc-incoming-label">
              <span className="cc-dot cc-dot-pulse" /> Chiamata in corso
            </span>
            <span className="cc-badge cc-badge-info">{outboundCall.status}</span>
          </div>

          <strong className="cc-incoming-name">
            {outboundCall.lastName} {outboundCall.firstName}
          </strong>
          <a className="cc-phone cc-phone-lg" href={`tel:${outboundCall.phone}`}>
            {outboundCall.phone}
          </a>

          <div className="cc-incoming-case">
            {outboundCall.externalRef ?? `#${outboundCall.caseId}`} · interno {outboundCall.extension}
          </div>

          <p className="cc-incoming-hint">
            La chiamata parte dal tuo interno: rispondi sul telefono o sull’app 3CX.
          </p>

          <div className="cc-incoming-actions">
            <button
              type="button"
              className="cc-primary cc-small"
              onClick={() => openCase(outboundCall.caseId)}
            >
              Apri pratica
            </button>
            <button type="button" className="cc-secondary cc-small" onClick={dismissOutbound}>
              Chiudi
            </button>
          </div>
        </aside>
      ) : null}
    </div>
  );
}
