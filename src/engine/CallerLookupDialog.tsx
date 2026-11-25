import { type FormEvent, useEffect, useState } from 'react';
import { errorMessage, lookupCases } from './api';
import { CASE_STATE_LABELS } from './labels';
import { navigate } from './routing';
import { useEngineStore } from './store';
import type { CaseItem, IncomingCall } from './types';

type Props = {
  incomingCall: IncomingCall;
  onClose: () => void;
};

function callerLabel(call: IncomingCall): string {
  const name = [call.firstName, call.lastName].filter(Boolean).join(' ');
  return name || call.callerName || 'Numero sconosciuto';
}

export function CallerLookupDialog({ incomingCall, onClose }: Props) {
  const me = useEngineStore((s) => s.me);
  const linkCallCase = useEngineStore((s) => s.linkCallCase);

  const [query, setQuery] = useState('');
  const [results, setResults] = useState<CaseItem[]>([]);
  const [searched, setSearched] = useState(false);
  const [loading, setLoading] = useState(false);
  const [openingId, setOpeningId] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && openingId === null) {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose, openingId]);

  if (!me) {
    return null;
  }

  async function handleSearch(event: FormEvent) {
    event.preventDefault();
    const term = query.trim();
    if (term.length < 2 || loading) {
      return;
    }

    setLoading(true);
    setError(null);
    try {
      const items = await lookupCases(term);
      setResults(items);
      setSearched(true);
    } catch (searchError) {
      setError(errorMessage(searchError));
    } finally {
      setLoading(false);
    }
  }

  async function handleOpen(item: CaseItem) {
    setOpeningId(item.id);
    setError(null);
    try {
      if (incomingCall.recordId !== null) {
        await linkCallCase(item.id);
      }
      navigate({ name: 'case', id: item.id });
      onClose();
    } catch (openError) {
      setError(errorMessage(openError));
    } finally {
      setOpeningId(null);
    }
  }

  return (
    <div
      className="cc-prompt-backdrop"
      role="presentation"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && openingId === null) {
          onClose();
        }
      }}
    >
      <div
        className="cc-prompt cc-lookup"
        role="dialog"
        aria-modal="true"
        aria-labelledby="lookup-title"
      >
        <div className="cc-lookup-head">
          <p className="cc-prompt-head">Chiamata in ingresso · {me.insurance.code}</p>
          <h2 id="lookup-title">Trova la pratica</h2>
          <p className="cc-muted">
            {callerLabel(incomingCall)} · {incomingCall.phone}
          </p>
        </div>

        <div className="cc-lookup-body">
          <p className="cc-rail-label">Prima la targa, poi il cognome</p>
          <form className="cc-lookup-form" onSubmit={handleSearch}>
            <input
              value={query}
              onChange={(event) => {
                setQuery(event.target.value);
                setSearched(false);
              }}
              placeholder="Targa (es. AB 123 CD) o cognome"
              maxLength={40}
              autoFocus
            />
            <button
              type="submit"
              className="cc-primary cc-small"
              disabled={loading || query.trim().length < 2}
            >
              {loading ? 'Ricerca…' : 'Cerca'}
            </button>
          </form>
          <p className="cc-muted cc-small-text">
            La ricerca copre solo le pratiche di {me.insurance.name}.
          </p>

          {error ? <div className="cc-alert">{error}</div> : null}

          {results.length > 0 ? (
            <div className="cc-lookup-results">
              <p className="cc-rail-label">
                {results.length} {results.length === 1 ? 'pratica trovata' : 'pratiche trovate'}
              </p>
              {results.map((item) => (
                <button
                  key={item.id}
                  type="button"
                  className="cc-lookup-result"
                  disabled={openingId !== null}
                  onClick={() => void handleOpen(item)}
                >
                  <span className="cc-lookup-result-main">
                    <strong>
                      {item.lastName} {item.firstName}
                    </strong>
                    <span className="cc-muted">
                      {item.plate ?? 'Targa non disponibile'} ·{' '}
                      {item.claimNumber ?? 'Nessun numero sinistro'} ·{' '}
                      {CASE_STATE_LABELS[item.state] ?? item.state}
                    </span>
                  </span>
                  <span className="cc-lookup-result-action">
                    {openingId === item.id ? 'Apertura…' : 'Apri'}
                  </span>
                </button>
              ))}
            </div>
          ) : searched && !loading ? (
            <div className="cc-lookup-empty">
              <p className="cc-rail-label">Nessuna pratica trovata</p>
              <p>Nessun risultato per «{query.trim()}».</p>
              <div className="cc-script">
                <p className="cc-rail-label">Cosa dire al cliente</p>
                <p>
                  «Non trovo il suo sinistro. Contatti la linea sinistri di{' '}
                  {me.insurance.name}
                  {me.insurance.contactPhone
                    ? ` al ${me.insurance.contactPhone}`
                    : ''}
                  .»
                </p>
                {!me.insurance.contactPhone ? (
                  <p className="cc-muted cc-small-text">
                    Numero della compagnia non configurato.
                  </p>
                ) : null}
              </div>
            </div>
          ) : null}
        </div>

        <div className="cc-lookup-foot">
          <button type="button" className="cc-secondary" onClick={onClose}>
            Chiudi
          </button>
        </div>
      </div>
    </div>
  );
}
