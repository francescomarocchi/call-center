import { useEffect, useMemo, useState } from 'react';
import { errorMessage, listCallbacks, nextCase } from './api';
import type { CaseQueue } from './api';
import { CASE_STATE_LABELS, PRIORITY_LABELS, callbackHint, formatDue, formatTime } from './labels';
import { navigate } from './routing';
import { useEngineStore } from './store';
import type { CaseItem } from './types';

const FILTERS: Array<{ id: CaseQueue; label: string; hint: string; archive?: boolean }> = [
  { id: 'all', label: 'Tutte', hint: 'Pratiche aperte della compagnia' },
  { id: 'claim-not-open', label: 'Sinistro non aperto', hint: 'Pratiche senza numero di sinistro' },
  { id: 'claim-open', label: 'Sinistro aperto', hint: 'Pratiche con numero di sinistro' },
  { id: 'callback', label: 'Da richiamare', hint: 'Pratiche in attesa di ricontatto' },
  { id: 'waiting-claim', label: 'In attesa sinistro', hint: 'Canalizzate in attesa del numero di sinistro' },
  { id: 'closed', label: 'Chiuse', hint: 'Archivio delle pratiche concluse', archive: true },
];

const PRIORITY_SYMBOL: Record<string, string> = {
  High: '▲',
  Normal: '■',
  Low: '●',
};

function stateTone(state: string): string {
  switch (state) {
    case 'ToCallBack':
      return 'cc-badge cc-badge-warn';
    case 'Channeled':
      return 'cc-badge cc-badge-ok';
    case 'NotChanneled':
      return 'cc-badge cc-badge-muted';
    case 'NotChannelable':
      return 'cc-badge cc-badge-danger';
    default:
      return 'cc-badge cc-badge-info';
  }
}

export function CasesScreen() {
  const me = useEngineStore((s) => s.me);
  const cases = useEngineStore((s) => s.cases);
  const loadingCases = useEngineStore((s) => s.loadingCases);
  const loadCases = useEngineStore((s) => s.loadCases);
  const companyRevision = useEngineStore((s) => s.companyRevision);
  const busy = useEngineStore((s) => s.incomingCall !== null || s.outboundCall !== null);

  const [queue, setQueue] = useState<CaseQueue>('all');
  const [search, setSearch] = useState('');
  const [callbacks, setCallbacks] = useState<CaseItem[]>([]);
  const [starting, setStarting] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void loadCases({ queue, search });
    }, 250);

    return () => window.clearTimeout(timer);
  }, [queue, search, loadCases, companyRevision]);

  useEffect(() => {
    let active = true;
    const load = () => {
      listCallbacks()
        .then((items) => {
          if (active) {
            setCallbacks(items);
          }
        })
        .catch(() => {
          // Banners are an enhancement; the queue stays usable without them.
        });
    };

    load();
    const timer = window.setInterval(load, 60_000);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, [companyRevision]);

  const mineCount = useMemo(
    () => cases.filter((item) => item.assignedOperatorId === me?.id).length,
    [cases, me?.id],
  );

  const activeFilter = FILTERS.find((item) => item.id === queue) ?? FILTERS[0];

  if (!me) {
    return null;
  }

  async function handleNext() {
    setStarting(true);
    setActionError(null);
    try {
      const next = await nextCase();
      navigate({ name: 'case', id: next.id });
    } catch (error) {
      setActionError(errorMessage(error));
    } finally {
      setStarting(false);
    }
  }

  return (
    <>
      <div className="cc-title-row cc-queue-head">
        <div>
          <h1>Coda di lavoro</h1>
          <p className="cc-muted">
            {cases.length} {cases.length === 1 ? 'pratica' : 'pratiche'}
            {queue === 'all' ? ' assegnabili' : ''} · {mineCount} tue
          </p>
        </div>
        <div className="cc-detail-actions">
          <button
            type="button"
            className="cc-primary"
            onClick={() => void handleNext()}
            disabled={starting || busy || (cases.length === 0 && queue !== 'closed')}
            title={
              busy
                ? 'Chiamata in corso'
                : cases.length === 0
                  ? 'Nessuna pratica assegnabile'
                  : 'Apre la pratica più urgente'
            }
          >
            {starting ? 'Apertura…' : 'Prossimo incarico'}
          </button>
        </div>
      </div>

      {actionError ? (
        <div className="cc-alert" role="alert">
          <span>{actionError}</span>
        </div>
      ) : null}

      {callbacks.length > 0 ? (
        <div className="cc-callbacks">
          {callbacks.map((item) => {
            const agreed = item.callbackKind === 'Agreed';
            return (
              <article
                key={item.id}
                className={`cc-callback ${agreed ? 'is-agreed' : 'is-mine'}`}
              >
                <div className="cc-callback-main">
                  <strong>
                    {agreed ? '◆ Ricontatto concordato' : '◇ Mio ricontatto'} alle{' '}
                    {formatTime(item.callbackAtUtc)}
                  </strong>
                  <span className="cc-callback-sub">
                    {item.lastName} {item.firstName} · {callbackHint(item.callbackAtUtc)}
                    {item.externalRef ? ` · ${item.externalRef}` : ''}
                  </span>
                </div>
                <a className="cc-secondary cc-small" href={`#/cases/${item.id}`}>
                  Apri
                </a>
              </article>
            );
          })}
        </div>
      ) : null}

      <div className="cc-filters" role="group" aria-label="Filtri coda">
        {FILTERS.map((item) => (
          <button
            key={item.id}
            type="button"
            aria-pressed={queue === item.id}
            className={[
              'cc-filter',
              queue === item.id ? 'is-active' : '',
              item.archive ? 'is-archive' : '',
            ]
              .filter(Boolean)
              .join(' ')}
            title={item.hint}
            onClick={() => setQueue(item.id)}
          >
            {item.label}
          </button>
        ))}
      </div>

      <div className="cc-toolbar cc-queue-toolbar">
        <label className="cc-field cc-field-inline">
          <span>Cerca</span>
          <input
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder="Nome, numero sinistro, compagnia, targa"
          />
        </label>
        <p className="cc-muted cc-queue-hint">{activeFilter.hint}</p>
      </div>

      <div className="cc-table-wrap">
        <table className="cc-table cc-queue-table">
          <colgroup>
            <col style={{ width: '78px' }} />
            <col style={{ width: '158px' }} />
            <col style={{ width: '90px' }} />
            <col style={{ width: '126px' }} />
            <col style={{ width: '118px' }} />
            <col style={{ width: '78px' }} />
            <col style={{ width: '96px' }} />
            <col style={{ width: '104px' }} />
            <col style={{ width: '150px' }} />
            <col style={{ width: '80px' }} />
          </colgroup>
          <thead>
            <tr>
              <th>Priorità</th>
              <th>Cliente</th>
              <th>Compagnia</th>
              <th>Sinistro</th>
              <th>Stato</th>
              <th>Tentativi</th>
              <th>Carrozzeria</th>
              <th>Scadenza</th>
              <th>In lavorazione</th>
              <th aria-label="Azioni" />
            </tr>
          </thead>
          <tbody>
            {loadingCases ? (
              <tr>
                <td colSpan={10} className="cc-empty">
                  Caricamento…
                </td>
              </tr>
            ) : cases.length === 0 ? (
              <tr>
                <td colSpan={10} className="cc-empty">
                  {queue === 'all' ? (
                    <>
                      <strong>Nessuna pratica assegnabile</strong>
                      <p className="cc-muted cc-small-text">
                        Prossimo incarico si riattiva quando ne arriva una.
                      </p>
                    </>
                  ) : (
                    'Nessuna pratica in questa coda.'
                  )}
                </td>
              </tr>
            ) : (
              cases.map((item) => {
                const lockedByMe = item.lockedByOperatorId === me.id;
                const lockedByOther =
                  item.lockedByOperatorId !== null && item.lockedByOperatorId !== me.id;
                return (
                  <tr key={item.id} id={`case-${item.id}`}>
                    <td>
                      <span className={`cc-priority is-${item.priority}`}>
                        <span aria-hidden="true">{PRIORITY_SYMBOL[item.priority] ?? '■'}</span>
                        {PRIORITY_LABELS[item.priority] ?? item.priority}
                      </span>
                    </td>
                    <td className="cc-queue-client">
                      <a className="cc-link" href={`#/cases/${item.id}`}>
                        <strong>
                          {item.lastName} {item.firstName}
                        </strong>
                      </a>
                      <small className="cc-muted">{item.externalRef ?? `#${item.id}`}</small>
                    </td>
                    <td>
                      <span className="cc-badge">{item.insuranceCode}</span>
                    </td>
                    <td className="cc-queue-claim">
                      {item.claimStatus === 'Open' ? (
                        <span className="cc-badge cc-badge-ok">
                          ● {item.claimNumber ?? 'Aperto'}
                        </span>
                      ) : (
                        <span className="cc-badge cc-badge-warn">○ Non aperto</span>
                      )}
                      <small className="cc-muted">Livello {item.claimLevel}</small>
                    </td>
                    <td>
                      <span className={stateTone(item.state)}>
                        {CASE_STATE_LABELS[item.state] ?? item.state}
                      </span>
                    </td>
                    <td className="cc-num cc-queue-attempts">
                      {item.attemptCount} di {item.maxAttempts}
                    </td>
                    <td className="cc-queue-workshop" title={item.workshopName ?? undefined}>
                      {item.workshopDistanceKm === null ? '—' : `${item.workshopDistanceKm} km`}
                    </td>
                    <td className="cc-queue-due">{formatDue(item.dueAtUtc)}</td>
                    <td className="cc-queue-lock">
                      {lockedByMe ? (
                        <span className="cc-badge cc-badge-info">In lavorazione (tu)</span>
                      ) : lockedByOther ? (
                        <span className="cc-badge cc-badge-danger">
                          Bloccata: {item.lockedByOperatorName ?? 'altro operatore'}
                        </span>
                      ) : (
                        <span className="cc-muted">—</span>
                      )}
                    </td>
                    <td className="cc-actions">
                      <a className="cc-link" href={`#/cases/${item.id}`}>
                        {queue === 'waiting-claim' ? 'Numero' : 'Apri'}
                      </a>
                    </td>
                  </tr>
                );
              })
            )}
          </tbody>
        </table>
      </div>
    </>
  );
}
