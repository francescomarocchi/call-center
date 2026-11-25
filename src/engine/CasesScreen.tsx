import { useEffect, useMemo, useState } from 'react';
import type { CaseQueue } from './api';
import { PRIORITY_LABELS, STATUS_LABELS } from './labels';
import { useEngineStore } from './store';
import type { CaseItem } from './types';

const QUEUES: Array<{ id: CaseQueue; label: string; hint: string }> = [
  { id: 'todo', label: 'Da lavorare', hint: 'Nuove e assegnate, ancora da contattare' },
  { id: 'progress', label: 'In lavorazione', hint: 'Pratiche con un contatto avviato' },
  { id: 'mine', label: 'Le mie', hint: 'Assegnate a te e non ancora chiuse' },
  { id: 'closed', label: 'Chiuse', hint: 'Pratiche concluse' },
  { id: 'all', label: 'Tutte', hint: 'Tutte le pratiche della compagnia' },
];

function statusTone(status: string): string {
  switch (status) {
    case 'New':
      return 'cc-badge cc-badge-warn';
    case 'Assigned':
      return 'cc-badge cc-badge-info';
    case 'InProgress':
      return 'cc-badge cc-badge-ok';
    case 'Closed':
      return 'cc-badge cc-badge-muted';
    default:
      return 'cc-badge';
  }
}

function priorityTone(priority: string): string {
  if (priority === 'High') {
    return 'cc-badge cc-badge-danger';
  }
  if (priority === 'Low') {
    return 'cc-badge cc-badge-muted';
  }
  return 'cc-badge';
}

export function CasesScreen() {
  const me = useEngineStore((s) => s.me);
  const cases = useEngineStore((s) => s.cases);
  const loadingCases = useEngineStore((s) => s.loadingCases);
  const loadCases = useEngineStore((s) => s.loadCases);
  const companyRevision = useEngineStore((s) => s.companyRevision);
  const assign = useEngineStore((s) => s.assign);
  const busy = useEngineStore((s) => s.incomingCall !== null || s.outboundCall !== null);

  const [queue, setQueue] = useState<CaseQueue>('todo');
  const [search, setSearch] = useState('');

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void loadCases({ queue, search });
    }, 250);

    return () => window.clearTimeout(timer);
  }, [queue, search, loadCases, companyRevision]);

  const mineCount = useMemo(
    () => cases.filter((item) => item.assignedOperatorId === me?.id).length,
    [cases, me?.id],
  );

  const activeQueue = QUEUES.find((item) => item.id === queue) ?? QUEUES[0];

  if (!me) {
    return null;
  }

  return (
    <>
      <div className="cc-title-row">
        <div>
          <h1>Code di lavoro</h1>
          <p className="cc-muted">
            Compagnia {me.insurance.code}. Scegli una coda, apri la pratica e chiama il cliente.
          </p>
        </div>
        <div className="cc-stats">
          <div>
            <strong>{cases.length}</strong>
            <span>in coda</span>
          </div>
          <div>
            <strong>{mineCount}</strong>
            <span>tue</span>
          </div>
        </div>
      </div>

      <div className="cc-tabs" role="tablist" aria-label="Code di lavoro">
        {QUEUES.map((item) => (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={queue === item.id}
            className={queue === item.id ? 'cc-tab is-active' : 'cc-tab'}
            title={item.hint}
            onClick={() => setQueue(item.id)}
          >
            {item.label}
          </button>
        ))}
      </div>

      <div className="cc-toolbar">
        <label className="cc-field cc-field-inline">
          <span>Cerca</span>
          <input
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder="Nome, telefono, pratica…"
          />
        </label>

        <p className="cc-muted cc-queue-hint">{activeQueue.hint}</p>
      </div>

      <div className="cc-table-wrap">
        <table className="cc-table">
          <thead>
            <tr>
              <th>Pratica</th>
              <th>Compagnia</th>
              <th>Cittadino</th>
              <th>Contatto</th>
              <th>Priorità</th>
              <th>Stato</th>
              <th>Assegnatario</th>
              <th aria-label="Azioni" />
            </tr>
          </thead>
          <tbody>
            {loadingCases ? (
              <tr>
                <td colSpan={8} className="cc-empty">
                  Caricamento…
                </td>
              </tr>
            ) : cases.length === 0 ? (
              <tr>
                <td colSpan={8} className="cc-empty">
                  Nessuna pratica in questa coda.
                </td>
              </tr>
            ) : (
              cases.map((item) => {
                const isMine = item.assignedOperatorId === me.id;
                return (
                  <tr key={item.id} id={`case-${item.id}`}>
                    <td>
                      <a className="cc-link" href={`#/cases/${item.id}`}>
                        <strong>{item.externalRef ?? `#${item.id}`}</strong>
                      </a>
                      <small className="cc-muted">#{item.id}</small>
                    </td>
                    <td>
                      <span className="cc-badge">{item.insuranceCode}</span>
                    </td>
                    <td>
                      <strong>
                        {item.lastName} {item.firstName}
                      </strong>
                      <small className="cc-muted">{item.taxCode ?? '—'}</small>
                    </td>
                    <td>
                      <a href={`tel:${item.phone}`} className="cc-phone">
                        {item.phone}
                      </a>
                      {item.email ? <small className="cc-muted">{item.email}</small> : null}
                    </td>
                    <td>
                      <span className={priorityTone(item.priority)}>
                        {PRIORITY_LABELS[item.priority] ?? item.priority}
                      </span>
                    </td>
                    <td>
                      <span className={statusTone(item.status)}>
                        {STATUS_LABELS[item.status] ?? item.status}
                      </span>
                    </td>
                    <td>{item.assignedOperatorName ?? <span className="cc-muted">—</span>}</td>
                    <td className="cc-actions">
                      {isMine ? (
                        <button
                          type="button"
                          className="cc-secondary cc-small"
                          disabled={busy}
                          title={busy ? 'Chiamata in corso' : undefined}
                          onClick={() => void assign(item.id, null)}
                        >
                          Rilascia
                        </button>
                      ) : (
                        <button
                          type="button"
                          className="cc-primary cc-small"
                          disabled={busy}
                          title={busy ? 'Chiamata in corso' : undefined}
                          onClick={() => void assign(item.id, me.id)}
                        >
                          Assegna a me
                        </button>
                      )}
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
