import { type FormEvent, useCallback, useEffect, useState } from 'react';
import { CallTable } from './CallTable';
import { WrapUpDialog } from './WrapUpDialog';
import { Pagination } from './Pagination';
import {
  createCaseNote,
  errorMessage,
  getCase,
  listCaseNotes,
  listCalls,
  openCase,
  releaseCase,
  setClaimNumber,
} from './api';
import { callWindowLabel, isCallWindowOpen } from './callWindow';
import {
  CALL_DISPOSITION_LABELS,
  CALL_STATUS_LABELS,
  CASE_STATE_LABELS,
  DIRECTION_LABELS,
  OUTCOME_LABELS,
  PRIORITY_LABELS,
  formatDateTime,
  formatDue,
  formatTime,
} from './labels';
import { samePhoneNumber } from './phone';
import { navigate } from './routing';
import { useEngineStore } from './store';
import type { CallRecord, CaseItem, CaseNote } from './types';

const CALLS_PAGE_SIZE = 10;
const CALLS_FETCH_LIMIT = 500;

const NOTE_VISIBILITY = {
  Internal: 'Interna',
  External: 'Esterna',
} as const;

type NoteVisibility = keyof typeof NOTE_VISIBILITY;

type Props = {
  id: number;
};

export function CaseDetail({ id }: Props) {
  const me = useEngineStore((s) => s.me);
  const busy = useEngineStore((s) => s.incomingCall !== null || s.outboundCall !== null);
  const startOutbound = useEngineStore((s) => s.startOutbound);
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
  const [releasing, setReleasing] = useState(false);
  const [wrapUpOpen, setWrapUpOpen] = useState(false);
  const [claimDraft, setClaimDraft] = useState('');
  const [claimSaving, setClaimSaving] = useState(false);
  const [claimError, setClaimError] = useState<string | null>(null);
  const [notes, setNotes] = useState<CaseNote[]>([]);
  const [notesLoading, setNotesLoading] = useState(true);
  const [noteDraft, setNoteDraft] = useState('');
  const [noteVisibility, setNoteVisibility] = useState<NoteVisibility>('Internal');
  const [savingNote, setSavingNote] = useState(false);
  const [noteError, setNoteError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setError(null);
    try {
      const base = await getCase(id);
      let fresh = base;

      // Take the single-worker lock (A2). If someone else holds it, the case
      // stays read-only and the banner shows who has it.
      if (
        base.status !== 'Closed' &&
        (base.lockedByOperatorId === null || base.lockedByOperatorId === me?.id)
      ) {
        try {
          fresh = await openCase(id);
        } catch {
          fresh = await getCase(id);
        }
      }

      setItem(fresh);
      setNotFound(false);
    } catch (loadError) {
      setNotFound(true);
      setError(errorMessage(loadError));
    } finally {
      setLoading(false);
    }
  }, [id, me?.id]);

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
          Torna alla coda di lavoro
        </a>
      </div>
    );
  }

  const lockedByOther =
    item.lockedByOperatorId !== null && item.lockedByOperatorId !== me?.id;
  const lockedByMe = item.lockedByOperatorId === me?.id;
  const closed = item.status === 'Closed';
  const readOnly = lockedByOther || closed;
  const hasOutcome = item.outcome !== null;

  const callBlockedReason = closed
    ? 'Pratica chiusa.'
    : hasOutcome
      ? `Esito già registrato: ${OUTCOME_LABELS[item.outcome!] ?? item.outcome}.`
      : lockedByOther
        ? `In lavorazione da ${item.lockedByOperatorName ?? 'un altro operatore'}.`
        : busy
          ? 'Chiamata in corso.'
          : item.attemptCount >= item.maxAttempts
            ? 'Numero massimo di tentativi raggiunto.'
            : !isCallWindowOpen(me?.callWindow)
              ? `Fuori dagli orari di chiamata consentiti (${callWindowLabel(me?.callWindow)}).`
              : null;
  const canCall = callBlockedReason === null;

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

  const lastCall = allCalls[0] ?? null;
  const lastNote = notes[0] ?? null;

  async function handleLink() {
    setLinking(true);
    await linkCallCase(item!.id);
    setLinking(false);
    setConfirmingLink(false);
  }

  async function handleRelease(goBack: boolean) {
    setReleasing(true);
    setError(null);
    try {
      if (item!.lockedByOperatorId === me?.id) {
        const updated = await releaseCase(item!.id);
        setItem(updated);
      }
      if (goBack) {
        navigate({ name: 'cases' });
      }
    } catch (releaseError) {
      setError(errorMessage(releaseError));
    } finally {
      setReleasing(false);
    }
  }

  async function handleOpenClaim(event: FormEvent) {
    event.preventDefault();
    const number = claimDraft.trim();
    if (!number || claimSaving) {
      return;
    }

    setClaimSaving(true);
    setClaimError(null);
    try {
      const updated = await setClaimNumber(item!.id, number);
      setItem(updated);
      setClaimDraft('');
    } catch (saveError) {
      setClaimError(errorMessage(saveError));
    } finally {
      setClaimSaving(false);
    }
  }

  async function handleWrapUpSaved(updated: CaseItem) {
    setItem(updated);
    setWrapUpOpen(false);
    try {
      const [freshNotes, freshCalls] = await Promise.all([
        listCaseNotes(id),
        listCalls({ caseId: id, take: CALLS_FETCH_LIMIT }),
      ]);
      setNotes(freshNotes);
      setAllCalls(freshCalls);
    } catch {
      // The case is already updated; failures here only affect the refresh.
    }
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
      const created = await createCaseNote(item!.id, body, noteVisibility);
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
          <button
            type="button"
            className="cc-link cc-back-link"
            onClick={() => void handleRelease(true)}
            disabled={releasing}
          >
            ← Coda di lavoro
          </button>
          <h1>
            {item.externalRef ?? `#${item.id}`}{' '}
            <span
              className={item.priority === 'High' ? 'cc-badge cc-badge-danger' : 'cc-badge'}
            >
              {PRIORITY_LABELS[item.priority] ?? item.priority}
            </span>{' '}
            <span className={`cc-badge ${stateTone(item.state)}`}>
              {CASE_STATE_LABELS[item.state] ?? item.state}
            </span>
            {readOnly && !closed ? (
              <span className="cc-badge cc-badge-danger">Sola lettura</span>
            ) : null}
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
            disabled={!canCall}
            title={callBlockedReason ?? undefined}
          >
            {busy ? 'In chiamata' : 'Chiama cliente'}
          </button>
          <button
            type="button"
            className="cc-secondary"
            onClick={() => setWrapUpOpen(true)}
            disabled={readOnly || hasOutcome}
            title={hasOutcome ? 'Esito già registrato' : undefined}
          >
            Chiudi chiamata
          </button>
          {lockedByMe ? (
            <button
              type="button"
              className="cc-secondary"
              disabled={releasing}
              onClick={() => void handleRelease(false)}
            >
              {releasing ? 'Rilascio…' : 'Rilascia pratica'}
            </button>
          ) : null}
          {liveLink && !readOnly ? (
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

      {lockedByOther ? (
        <div className="cc-alert cc-alert-warn" role="status">
          <span>
            <strong>{item.lockedByOperatorName ?? 'Un altro operatore'}</strong> sta lavorando
            su questa pratica
            {item.lockedAtUtc ? ` dalle ${formatTime(item.lockedAtUtc)}` : ''} · Sola lettura.
          </span>
        </div>
      ) : null}

      <div className="cc-case-layout">
        <aside className="cc-rail cc-rail-left">
          <section className="cc-card cc-rail-card cc-context-card">
            <h2>Contesto pratica</h2>
            <div className="cc-context-client">
              <strong>
                {item.firstName} {item.lastName}
              </strong>
              <a className="cc-phone" href={`tel:${item.phone}`}>
                {item.phone}
              </a>
              <span className="cc-muted">{item.address ?? 'Indirizzo non disponibile'}</span>
            </div>

            <div className="cc-context-claim">
              {item.claimStatus === 'Open' ? (
                <span className="cc-badge cc-badge-ok">
                  ● {item.claimNumber ?? 'Sinistro aperto'}
                </span>
              ) : (
                <span className="cc-badge cc-badge-warn">○ Sinistro non aperto</span>
              )}
              <span className="cc-muted">Livello {item.claimLevel}</span>
            </div>

            <dl>
              <dt>Compagnia</dt>
              <dd>{item.insuranceCode}</dd>
              <dt>Numero sinistro</dt>
              <dd>{item.claimNumber ?? 'Ancora nessuno'}</dd>
              <dt>Tipo sinistro</dt>
              <dd>{item.claimType ?? '—'}</dd>
              <dt>Targa</dt>
              <dd>{item.plate ?? '—'}</dd>
              <dt>Stato</dt>
              <dd>{CASE_STATE_LABELS[item.state] ?? item.state}</dd>
              <dt>Esito pratica</dt>
              <dd>{item.outcome ? (OUTCOME_LABELS[item.outcome] ?? item.outcome) : 'Ancora nessuno'}</dd>
            </dl>

            <p className="cc-rail-label">
              Storico chiamate · {item.attemptCount} di {item.maxAttempts} tentativi
            </p>
            {allCalls.length === 0 ? (
              <p className="cc-muted cc-small-text">Nessuna chiamata.</p>
            ) : (
              allCalls.slice(0, 3).map((call) => (
                <p key={call.id} className="cc-history-line">
                  <span aria-hidden="true">{call.direction === 'Outbound' ? '↗' : '↙'}</span>{' '}
                  {DIRECTION_LABELS[call.direction] ?? call.direction} ·{' '}
                  {formatDateTime(call.startedAtUtc)} ·{' '}
                  {call.disposition
                    ? (CALL_DISPOSITION_LABELS[call.disposition] ?? call.disposition)
                    : (CALL_STATUS_LABELS[call.status] ?? call.status)}
                </p>
              ))
            )}

            <p className="cc-rail-label">Documenti</p>
            <p className="cc-muted cc-small-text">Nessun allegato.</p>
          </section>
        </aside>

        <div className="cc-case-center">
          <section className="cc-card cc-action-card">
            <div className="cc-action-head">
              <div>
                <h2>
                  Chiama {item.firstName} {item.lastName}
                </h2>
                <p className="cc-muted">
                  In uscita dal tuo interno {me?.extension ?? '—'} · {item.insuranceCode}
                </p>
              </div>
              <div className="cc-action-buttons">
                <button
                  type="button"
                  className="cc-primary"
                  onClick={() => void startOutbound(item)}
                  disabled={!canCall}
                  title={callBlockedReason ?? undefined}
                >
                  {busy ? 'In chiamata' : 'Chiama cliente'}
                </button>
                <button
                  type="button"
                  className="cc-secondary"
                  onClick={() => setWrapUpOpen(true)}
                  disabled={readOnly || hasOutcome}
                >
                  Chiudi chiamata
                </button>
              </div>
            </div>
            <p className="cc-muted cc-action-hint">
              {callBlockedReason ??
                'La chiamata passa dal backend ed è collegata alla pratica fin dall’inizio.'}
            </p>
          </section>

          <section className="cc-card cc-summary-card">
            <p className="cc-rail-label">Riepilogo pratica</p>
            <p>
              Priorità {PRIORITY_LABELS[item.priority]?.toLowerCase() ?? item.priority} · Scade{' '}
              {formatDue(item.dueAtUtc)}
              {item.workshopName
                ? ` · ${item.workshopName}${
                    item.workshopDistanceKm !== null ? ` a ${item.workshopDistanceKm} km` : ''
                  }`
                : ''}
            </p>
          </section>

          {item.outcome === 'Channeled' ? (
            <section className="cc-card cc-claim-card">
              {item.claimStatus === 'Open' ? (
                <>
                  <p className="cc-rail-label">Canalizzato · Sinistro aperto</p>
                  <p>
                    <strong>{item.claimNumber}</strong>
                    {item.workshopName ? ` · ${item.workshopName}` : ''}
                  </p>
                  <p className="cc-muted cc-small-text">
                    Pratica creata in MyCarSafe (simulata) · JOB-
                    {String(item.id).padStart(6, '0')}
                  </p>
                </>
              ) : (
                <>
                  <p className="cc-rail-label">Canalizzato · In attesa sinistro</p>
                  <p className="cc-muted cc-small-text">
                    L’email di apertura sinistro è stata inviata (simulata). Inserisci il numero
                    quando arriva dalla compagnia.
                  </p>
                  <form className="cc-claim-form" onSubmit={handleOpenClaim}>
                    <input
                      value={claimDraft}
                      onChange={(event) => setClaimDraft(event.target.value)}
                      placeholder="SN-000123"
                      maxLength={64}
                      disabled={claimSaving || lockedByOther}
                    />
                    <button
                      type="submit"
                      className="cc-primary cc-small"
                      disabled={claimSaving || lockedByOther || !claimDraft.trim()}
                    >
                      {claimSaving ? 'Salvataggio…' : 'Apri sinistro'}
                    </button>
                  </form>
                  {claimError ? <div className="cc-alert">{claimError}</div> : null}
                </>
              )}
            </section>
          ) : item.outcome ? (
            <section className="cc-card cc-claim-card">
              <p className="cc-rail-label">Esito definitivo</p>
              <p>
                <strong>{OUTCOME_LABELS[item.outcome] ?? item.outcome}</strong>
                {item.outcomeSubstate ? ` · ${item.outcomeSubstate}` : ''}
              </p>
              <p className="cc-muted cc-small-text">La pratica è chiusa.</p>
            </section>
          ) : null}

          <section className="cc-card cc-recent-card">
            <p className="cc-rail-label">Attività recente</p>
            {lastCall === null && lastNote === null ? (
              <p className="cc-muted">Nessuna attività recente.</p>
            ) : (
              <ul className="cc-recent-list">
                {lastCall ? (
                  <li>
                    Ultimo tentativo: {formatDateTime(lastCall.startedAtUtc)},{' '}
                    {lastCall.disposition
                      ? (CALL_DISPOSITION_LABELS[lastCall.disposition] ?? lastCall.disposition)
                      : (CALL_STATUS_LABELS[lastCall.status] ?? lastCall.status)}.
                  </li>
                ) : null}
                {lastNote ? (
                  <li>
                    Ultima nota {NOTE_VISIBILITY[lastNote.visibility as NoteVisibility] ?? 'interna'}
                    : {formatDateTime(lastNote.createdAtUtc)}.
                  </li>
                ) : null}
              </ul>
            )}
          </section>
        </div>

        <aside className="cc-rail cc-rail-right">
          <section className="cc-card cc-rail-card">
            <h2>Leve commerciali</h2>
            <p className="cc-muted cc-small-text">Nessuna leva configurata.</p>
          </section>

          <section className="cc-card cc-rail-card cc-diary">
            <h2>Diario pratica</h2>

            <div className="cc-note-toggle" role="group" aria-label="Tipo di nota">
              <button
                type="button"
                className={noteVisibility === 'Internal' ? 'is-active' : ''}
                aria-pressed={noteVisibility === 'Internal'}
                onClick={() => setNoteVisibility('Internal')}
              >
                Nota interna
              </button>
              <button
                type="button"
                className={noteVisibility === 'External' ? 'is-active' : ''}
                aria-pressed={noteVisibility === 'External'}
                onClick={() => setNoteVisibility('External')}
              >
                Nota esterna
              </button>
            </div>
            <p className="cc-muted cc-note-hint">
              {readOnly
                ? 'Sola lettura: non puoi aggiungere note.'
                : noteVisibility === 'Internal'
                  ? 'Visibile solo al call center.'
                  : 'Visibile anche al cliente e alla compagnia.'}
            </p>

            <form className="cc-note-form" onSubmit={handleAddNote}>
              <textarea
                value={noteDraft}
                onChange={(event) => setNoteDraft(event.target.value)}
                placeholder="Scrivi una nota…"
                rows={3}
                maxLength={2000}
                disabled={savingNote || readOnly}
              />
              <div className="cc-note-form-actions">
                <span className="cc-muted">{noteDraft.length}/2000</span>
                <button
                  type="submit"
                  className="cc-primary cc-small"
                  disabled={savingNote || readOnly || !noteDraft.trim()}
                >
                  {savingNote ? 'Salvataggio…' : 'Aggiungi nota'}
                </button>
              </div>
            </form>

            {noteError ? <div className="cc-alert">{noteError}</div> : null}

            {notesLoading ? (
              <p className="cc-muted">Caricamento note…</p>
            ) : notes.length === 0 ? (
              <p className="cc-muted cc-small-text">Nessuna nota per questa pratica.</p>
            ) : (
              <ul className="cc-notes">
                {notes.map((note) => {
                  const visibility = note.visibility as NoteVisibility;
                  return (
                    <li key={note.id} className="cc-note">
                      <div className="cc-note-meta">
                        <strong>
                          {note.authorOperatorId === me?.id
                            ? `${note.authorName ?? 'Tu'} (tu)`
                            : (note.authorName ?? 'Operatore')}
                        </strong>
                        <time dateTime={note.createdAtUtc}>
                          {formatDateTime(note.createdAtUtc)}
                        </time>
                      </div>
                      <span
                        className={
                          visibility === 'External'
                            ? 'cc-badge cc-badge-info cc-note-visibility'
                            : 'cc-badge cc-badge-warn cc-note-visibility'
                        }
                      >
                        {NOTE_VISIBILITY[visibility] ?? 'Interna'}
                      </span>
                      <p className="cc-note-body">{note.body}</p>
                    </li>
                  );
                })}
              </ul>
            )}
          </section>
        </aside>
      </div>

      <h2 className="cc-section-title">Storico chiamate</h2>
      <CallTable records={calls} loading={loadingCalls} />
      <Pagination
        page={callsPage}
        total={allCalls.length}
        pageSize={CALLS_PAGE_SIZE}
        disabled={loadingCalls}
        onChange={setCallsPage}
      />

      {wrapUpOpen ? (
        <WrapUpDialog
          caseItem={item}
          onClose={() => setWrapUpOpen(false)}
          onSaved={(updated) => void handleWrapUpSaved(updated)}
        />
      ) : null}
    </>
  );
}

function stateTone(state: string): string {
  switch (state) {
    case 'ToCallBack':
      return 'cc-badge-warn';
    case 'Channeled':
      return 'cc-badge-ok';
    case 'NotChanneled':
      return 'cc-badge-muted';
    case 'NotChannelable':
      return 'cc-badge-danger';
    default:
      return 'cc-badge-info';
  }
}
