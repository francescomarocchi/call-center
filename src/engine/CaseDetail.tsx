import { useCallback, useEffect, useState } from 'react';
import { CallTable } from './CallTable';
import { errorMessage, getCase, listCalls } from './api';
import { PRIORITY_LABELS, STATUS_LABELS, formatDate, formatDateTime } from './labels';
import { useEngineStore } from './store';
import type { CallRecord, CaseItem } from './types';

type Props = {
  id: number;
};

export function CaseDetail({ id }: Props) {
  const me = useEngineStore((s) => s.me);
  const busy = useEngineStore((s) => s.incomingCall !== null || s.outboundCall !== null);
  const startOutbound = useEngineStore((s) => s.startOutbound);
  const assign = useEngineStore((s) => s.assign);
  const callsRevision = useEngineStore((s) => s.callsRevision);

  const [item, setItem] = useState<CaseItem | null>(null);
  const [calls, setCalls] = useState<CallRecord[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadingCalls, setLoadingCalls] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notFound, setNotFound] = useState(false);

  const load = useCallback(async () => {
    setError(null);
    try {
      const caseItem = await getCase(id);
      setItem(caseItem);
      setNotFound(false);
    } catch (loadError) {
      setNotFound(true);
      setError(errorMessage(loadError));
    } finally {
      setLoading(false);
    }
  }, [id]);

  useEffect(() => {
    setLoading(true);
    void load();
  }, [load]);

  useEffect(() => {
    let active = true;
    setLoadingCalls(true);
    listCalls({ caseId: id })
      .then((records) => {
        if (active) {
          setCalls(records);
        }
      })
      .catch((loadError) => {
        if (active) {
          setError(errorMessage(loadError));
        }
      })
      .finally(() => {
        if (active) {
          setLoadingCalls(false);
        }
      });

    return () => {
      active = false;
    };
  }, [id, callsRevision]);

  if (loading) {
    return <p className="cc-muted">Caricamento pratica…</p>;
  }

  if (notFound || !item) {
    return (
      <div className="cc-card cc-detail-card">
        <p>Pratica non trovata.</p>
        <a className="cc-link" href="#/">
          Torna alle pratiche
        </a>
      </div>
    );
  }

  const isMine = item.assignedOperatorId === me?.id;

  async function handleAssign() {
    if (!me) {
      return;
    }
    await assign(item!.id, isMine ? null : me.id);
    await load();
  }

  return (
    <>
      <div className="cc-detail-head">
        <div>
          <a className="cc-link" href="#/">
            ← Pratiche
          </a>
          <h1>
            {item.externalRef ?? `#${item.id}`}{' '}
            <span className={item.priority === 'High' ? 'cc-badge cc-badge-danger' : 'cc-badge'}>
              {PRIORITY_LABELS[item.priority] ?? item.priority}
            </span>
          </h1>
          <p className="cc-muted">
            {item.lastName} {item.firstName} · {item.insuranceCode}
          </p>
        </div>
        <div className="cc-detail-actions">
          <button
            type="button"
            className="cc-primary"
            onClick={() => void startOutbound(item)}
            disabled={busy || item.status === 'Closed'}
            title={busy ? 'Chiamata in corso' : undefined}
          >
            {busy ? 'In chiamata' : 'Chiama cliente'}
          </button>
          <button
            type="button"
            className="cc-secondary"
            disabled={busy}
            title={busy ? 'Chiamata in corso' : undefined}
            onClick={() => void handleAssign()}
          >
            {isMine ? 'Rilascia' : 'Assegna a me'}
          </button>
        </div>
      </div>

      {error ? <div className="cc-alert">{error}</div> : null}

      <div className="cc-detail-grid">
        <section className="cc-card cc-detail-card">
          <h2>Cittadino</h2>
          <dl>
            <dt>Nome</dt>
            <dd>
              {item.firstName} {item.lastName}
            </dd>
            <dt>Codice fiscale</dt>
            <dd>{item.taxCode ?? '—'}</dd>
            <dt>Data di nascita</dt>
            <dd>{formatDate(item.birthDate)}</dd>
            <dt>Email</dt>
            <dd>{item.email ?? '—'}</dd>
          </dl>
        </section>

        <section className="cc-card cc-detail-card">
          <h2>Contatto</h2>
          <a className="cc-phone cc-phone-lg" href={`tel:${item.phone}`}>
            {item.phone}
          </a>
          <p className="cc-muted">Numero da chiamare per questa pratica.</p>
        </section>

        <section className="cc-card cc-detail-card">
          <h2>Pratica</h2>
          <dl>
            <dt>Stato</dt>
            <dd>{STATUS_LABELS[item.status] ?? item.status}</dd>
            <dt>Assegnatario</dt>
            <dd>{item.assignedOperatorName ?? 'Non assegnata'}</dd>
            <dt>Creata</dt>
            <dd>{formatDateTime(item.createdAtUtc)}</dd>
            <dt>Interno operatore</dt>
            <dd>{me?.extension ?? '—'}</dd>
          </dl>
        </section>
      </div>

      <h2 className="cc-section-title">Chiamate della pratica</h2>
      <CallTable records={calls} loading={loadingCalls} />
    </>
  );
}
