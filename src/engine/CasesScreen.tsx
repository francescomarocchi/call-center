import { useEffect, useMemo, useState } from 'react';
import { PRIORITY_LABELS, STATUS_LABELS } from './labels';
import { useEngineStore } from './store';
import type { CaseItem } from './types';

function caseTone(item: CaseItem): string {
  if (item.status === 'Closed') {
    return 'cc-badge cc-badge-muted';
  }
  if (item.priority === 'High') {
    return 'cc-badge cc-badge-danger';
  }
  if (item.status === 'InProgress') {
    return 'cc-badge cc-badge-info';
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

  const [assignedToMe, setAssignedToMe] = useState(false);
  const [status, setStatus] = useState('');
  const [search, setSearch] = useState('');

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void loadCases({ assignedToMe, status, search });
    }, 250);

    return () => window.clearTimeout(timer);
  }, [assignedToMe, status, search, loadCases, companyRevision]);

  const mineCount = useMemo(
    () => cases.filter((item) => item.assignedOperatorId === me?.id).length,
    [cases, me?.id],
  );

  if (!me) {
    return null;
  }

  return (
    <>
      <div className="cc-title-row">
        <div>
          <h1>Pratiche</h1>
          <p className="cc-muted">
            Della compagnia {me.insurance.code}. Apri una pratica per il dettaglio e le chiamate.
          </p>
        </div>
        <div className="cc-stats">
          <div>
            <strong>{cases.length}</strong>
            <span>caricate</span>
          </div>
          <div>
            <strong>{mineCount}</strong>
            <span>tue</span>
          </div>
        </div>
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

        <label className="cc-field cc-field-inline">
          <span>Stato</span>
          <select value={status} onChange={(event) => setStatus(event.target.value)}>
            <option value="">Tutti</option>
            <option value="New">Nuova</option>
            <option value="Assigned">Assegnata</option>
            <option value="InProgress">In lavorazione</option>
            <option value="Closed">Chiusa</option>
          </select>
        </label>

        <label className="cc-check">
          <input
            type="checkbox"
            checked={assignedToMe}
            onChange={(event) => setAssignedToMe(event.target.checked)}
          />
          Solo le mie
        </label>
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
                  Nessuna pratica con questi filtri.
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
                      <span className={item.priority === 'High' ? 'cc-badge cc-badge-danger' : 'cc-badge'}>
                        {PRIORITY_LABELS[item.priority] ?? item.priority}
                      </span>
                    </td>
                    <td>
                      <span className={caseTone(item)}>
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
