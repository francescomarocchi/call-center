import { type FormEvent, useCallback, useEffect, useState } from 'react';
import { CallTable } from './CallTable';
import { Pagination } from './Pagination';
import { createCaseNote, errorMessage, getCase, listCaseNotes, listCalls } from './api';
import { PRIORITY_LABELS, STATUS_LABELS, formatDate, formatDateTime } from './labels';
import { samePhoneNumber } from './phone';
import { useEngineStore } from './store';
import type { CallRecord, CaseItem, CaseNote } from './types';

const CALLS_PAGE_SIZE = 10;
const CALLS_FETCH_LIMIT = 500;

type Props = {
  id: number;
};

export function CaseDetail({ id }: Props) {
  const me = useEngineStore((s) => s.me);
  const busy = useEngineStore((s) => s.incomingCall !== null || s.outboundCall !== null);
  const startOutbound = useEngineStore((s) => s.startOutbound);
  const assign = useEngineStore((s) => s.assign);
  const linkCallCase = useEngineStore((s) => s.linkCallCase);
  const incomingCall = useEngineStore((s) => s.incomingCall);
  const callsRevision = useEngineStore((s) => s.callsRevision);

  const [item, setItem] = useState<CaseItem | null>(null);
  const [allCalls, setAllCalls] = useState<CallRecord[]>([]);
  const [callsPage, setCallsPage] = useState(1);
  const [loading, setLoading] = useState(true);
  const [loadingCalls, setLoadingCalls] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notFound, setNotFound] = useState(false);
  const [confirmingLink, setConfirmingLink] = useState(false);
  const [linking, setLinking] = useState(false);
  const [notes, setNotes] = useState<CaseNote[]>([]);
  const [notesLoading, setNotesLoading] = useState(true);
  const [noteDraft, setNoteDraft] = useState('');
  const [savingNote, setSavingNote] = useState(false);
  const [noteError, setNoteError] = useState<string | null>(null);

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
    listCalls({ caseId: id, take: CALLS_FETCH_LIMIT })
      .then((items) => {
        if (active) {
          setAllCalls(items);
          const pageCount = Math.max(1, Math.ceil(items.length / CALLS_PAGE_SIZE));
          setCallsPage((current) => Math.min(current, pageCount));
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

  useEffect(() => {
    setConfirmingLink(false);
  }, [incomingCall?.recordId, incomingCall?.caseId, id]);

  useEffect(() => {
    let active = true;
    setNotesLoading(true);
    setNoteError(null);
    setNoteDraft('');

    listCaseNotes(id)
      .then((items) => {
        if (active) {
          setNotes(items);
        }
      })
      .catch((loadError) => {
        if (active) {
          setNoteError(errorMessage(loadError));
        }
      })
      .finally(() => {
        if (active) {
          setNotesLoading(false);
        }
      });

    return () => {
      active = false;
    };
  }, [id]);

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

  const liveLink =
    incomingCall &&
    typeof incomingCall.recordId === 'number' &&
    samePhoneNumber(incomingCall.phone, item.phone)
      ? incomingCall
      : null;

  const calls = allCalls.slice(
    (callsPage - 1) * CALLS_PAGE_SIZE,
    callsPage * CALLS_PAGE_SIZE,
  );

  async function handleAssign() {
    if (!me) {
      return;
    }
    await assign(item!.id, isMine ? null : me.id);
    await load();
  }

  async function handleLink() {
    setLinking(true);
    await linkCallCase(item!.id);
    setLinking(false);
    setConfirmingLink(false);
  }

  async function handleAddNote(event: FormEvent) {
    event.preventDefault();
    const body = noteDraft.trim();
    if (!body || savingNote) {
      return;
    }

    setSavingNote(true);
    setNoteError(null);
    try {
      const created = await createCaseNote(item!.id, body);
      setNotes((current) => [created, ...current]);
      setNoteDraft('');
    } catch (saveError) {
      setNoteError(errorMessage(saveError));
    } finally {
      setSavingNote(false);
    }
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
          {liveLink && item.status !== 'Closed' ? (
            liveLink.caseId === item.id ? (
              <span className="cc-badge cc-badge-info" title="La chiamata in corso è collegata a questa pratica">
                Chiamata collegata
              </span>
            ) : confirmingLink ? (
              <>
                <button
                  type="button"
                  className="cc-primary"
                  disabled={linking}
                  title={`Collega la chiamata di ${liveLink.phone} a ${item.externalRef ?? `#${item.id}`}`}
                  onClick={() => void handleLink()}
                >
                  {linking
                    ? 'Collegamento…'
                    : liveLink.caseId === null
                      ? 'Conferma collegamento'
                      : 'Conferma cambio'}
                </button>
                <button
                  type="button"
                  className="cc-secondary"
                  disabled={linking}
                  onClick={() => setConfirmingLink(false)}
                >
                  Annulla
                </button>
              </>
            ) : (
              <button
                type="button"
                className="cc-primary"
                title={`Chiamata in corso da ${liveLink.phone}`}
                onClick={() => setConfirmingLink(true)}
              >
                {liveLink.caseId === null ? 'Collega chiamata' : 'Cambia pratica'}
              </button>
            )
          ) : null}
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

      <section className="cc-card cc-detail-card cc-notes-card">
        <h2>Note</h2>
        <form className="cc-note-form" onSubmit={handleAddNote}>
          <textarea
            value={noteDraft}
            onChange={(event) => setNoteDraft(event.target.value)}
            placeholder="Scrivi una nota sulla conversazione…"
            rows={3}
            maxLength={2000}
            disabled={savingNote}
          />
          <div className="cc-note-form-actions">
            <span className="cc-muted">{noteDraft.length}/2000</span>
            <button
              type="submit"
              className="cc-primary cc-small"
              disabled={savingNote || !noteDraft.trim()}
            >
              {savingNote ? 'Salvataggio…' : 'Aggiungi nota'}
            </button>
          </div>
        </form>

        {noteError ? <div className="cc-alert">{noteError}</div> : null}

        {notesLoading ? (
          <p className="cc-muted">Caricamento note…</p>
        ) : notes.length === 0 ? (
          <p className="cc-muted">Nessuna nota per questa pratica.</p>
        ) : (
          <ul className="cc-notes">
            {notes.map((note) => (
              <li key={note.id} className="cc-note">
                <div className="cc-note-meta">
                  <strong>
                    {note.authorOperatorId === me?.id
                      ? `${note.authorName ?? 'Tu'} (tu)`
                      : (note.authorName ?? 'Operatore')}
                  </strong>
                  <time dateTime={note.createdAtUtc}>{formatDateTime(note.createdAtUtc)}</time>
                </div>
                <p className="cc-note-body">{note.body}</p>
              </li>
            ))}
          </ul>
        )}
      </section>

      <h2 className="cc-section-title">Chiamate della pratica</h2>
      <CallTable records={calls} loading={loadingCalls} />
      <Pagination
        page={callsPage}
        total={allCalls.length}
        pageSize={CALLS_PAGE_SIZE}
        disabled={loadingCalls}
        onChange={setCallsPage}
      />
    </>
  );
}
