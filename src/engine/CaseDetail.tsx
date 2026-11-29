import { type FormEvent, useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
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
  DEFAULT_PAGE_SIZE,
  JOB_NUMBER_PAD,
  MAX_CLAIM_NUMBER_LENGTH,
  MAX_FETCH_LIMIT,
  MAX_NOTE_LENGTH,
  RECENT_CALLS_LIMIT,
} from './constants';
import {
  callDispositionLabel,
  callStatusLabel,
  caseStateLabel,
  directionLabel,
  formatDateTime,
  formatDue,
  formatTime,
  noteVisibilityLabel,
  outcomeLabel,
  priorityLabel,
} from './labels';
import { samePhoneNumber } from './phone';
import { navigate } from './routing';
import { useEngineStore } from './store';
import type { CallRecord, CaseItem, CaseNote } from './types';

const CALLS_PAGE_SIZE = DEFAULT_PAGE_SIZE;
const CALLS_FETCH_LIMIT = MAX_FETCH_LIMIT;

type NoteVisibility = 'Internal' | 'External';

type Props = {
  id: number;
};

export function CaseDetail({ id }: Props) {
  const { t } = useTranslation();
  const me = useEngineStore((s) => s.me);
  const busy = useEngineStore((s) => s.incomingCall !== null || s.outboundCall !== null);
  const startOutbound = useEngineStore((s) => s.startOutbound);
  const linkCallCase = useEngineStore((s) => s.linkCallCase);
  const incomingCall = useEngineStore((s) => s.incomingCall);
  const callsRevision = useEngineStore((s) => s.callsRevision);
  const pendingWrapUp = useEngineStore((s) => s.pendingWrapUp);
  const clearPendingWrapUp = useEngineStore((s) => s.clearPendingWrapUp);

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
  const [wrapUpCallId, setWrapUpCallId] = useState<number | null>(null);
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

  // A call-ended event asks for the wrap-up of this case. Open the dialog as
  // soon as the case (and its lock state) is known.
  useEffect(() => {
    if (!pendingWrapUp || pendingWrapUp.caseId !== id || loading) {
      return;
    }

    if (notFound || !item) {
      clearPendingWrapUp();
      setError(t('caseDetail.wrapUpCaseMissing'));
      return;
    }

    if (
      item.status === 'Closed' ||
      item.outcome !== null ||
      (item.lockedByOperatorId !== null && item.lockedByOperatorId !== me?.id)
    ) {
      clearPendingWrapUp();
      setError(t('caseDetail.wrapUpUnavailable'));
      return;
    }

    setWrapUpCallId(pendingWrapUp.callId);
    setWrapUpOpen(true);
    clearPendingWrapUp();
  }, [
    pendingWrapUp,
    id,
    loading,
    notFound,
    item,
    me?.id,
    clearPendingWrapUp,
    t,
  ]);

  if (loading) {
    return <p className="cc-muted">{t('caseDetail.loading')}</p>;
  }

  if (notFound || !item) {
    return (
      <div className="cc-card cc-detail-card">
        <p>{t('caseDetail.notFound')}</p>
        <a className="cc-link" href="#/">
          {t('caseDetail.backToQueue')}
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
    ? t('caseDetail.block.closed')
    : hasOutcome
      ? t('caseDetail.block.outcome', { outcome: outcomeLabel(item.outcome) })
      : lockedByOther
        ? t('caseDetail.block.locked', {
            name: item.lockedByOperatorName ?? t('caseDetail.block.lockedFallback'),
          })
        : busy
          ? t('caseDetail.block.busy')
          : item.attemptCount >= item.maxAttempts
            ? t('caseDetail.block.maxAttempts')
            : !isCallWindowOpen(me?.callWindow)
              ? t('caseDetail.block.outsideWindow', {
                  window: callWindowLabel(me?.callWindow),
                })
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

  function openWrapUp(callId: number | null = null) {
    setWrapUpCallId(callId);
    setWrapUpOpen(true);
  }

  async function handleWrapUpSaved(updated: CaseItem) {
    setItem(updated);
    setWrapUpOpen(false);
    setWrapUpCallId(null);
    window.dispatchEvent(new Event('cc:agenda-changed'));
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
            {t('caseDetail.back')}
          </button>
          <h1>
            {item.externalRef ?? `#${item.id}`}{' '}
            <span
              className={item.priority === 'High' ? 'cc-badge cc-badge-danger' : 'cc-badge'}
            >
              {priorityLabel(item.priority)}
            </span>{' '}
            <span className={`cc-badge ${stateTone(item.state)}`}>
              {caseStateLabel(item.state)}
            </span>
            {readOnly && !closed ? (
              <span className="cc-badge cc-badge-danger">{t('caseDetail.readOnly')}</span>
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
            {busy ? t('caseDetail.actions.inCall') : t('caseDetail.actions.call')}
          </button>
          <button
            type="button"
            className="cc-secondary"
            onClick={() => openWrapUp()}
            disabled={readOnly || hasOutcome}
            title={hasOutcome ? t('caseDetail.actions.outcomeRecorded') : undefined}
          >
            {t('caseDetail.actions.wrapUp')}
          </button>
          {lockedByMe ? (
            <button
              type="button"
              className="cc-secondary"
              disabled={releasing}
              onClick={() => void handleRelease(false)}
            >
              {releasing
                ? t('caseDetail.actions.releasing')
                : t('caseDetail.actions.release')}
            </button>
          ) : null}
          {liveLink && !readOnly ? (
            liveLink.caseId === item.id ? (
              <span
                className="cc-badge cc-badge-info"
                title={t('caseDetail.actions.linkedTitle')}
              >
                {t('caseDetail.actions.linked')}
              </span>
            ) : confirmingLink ? (
              <>
                <button
                  type="button"
                  className="cc-primary"
                  disabled={linking}
                  title={t('caseDetail.actions.linkTitle', {
                    phone: liveLink.phone,
                    ref: item.externalRef ?? `#${item.id}`,
                  })}
                  onClick={() => void handleLink()}
                >
                  {linking
                    ? t('caseDetail.actions.linking')
                    : liveLink.caseId === null
                      ? t('caseDetail.actions.confirmLink')
                      : t('caseDetail.actions.confirmChange')}
                </button>
                <button
                  type="button"
                  className="cc-secondary"
                  disabled={linking}
                  onClick={() => setConfirmingLink(false)}
                >
                  {t('common.cancel')}
                </button>
              </>
            ) : (
              <button
                type="button"
                className="cc-primary"
                title={t('caseDetail.actions.liveTitle', { phone: liveLink.phone })}
                onClick={() => setConfirmingLink(true)}
              >
                {liveLink.caseId === null
                  ? t('caseDetail.actions.linkCall')
                  : t('caseDetail.actions.changeCase')}
              </button>
            )
          ) : null}
        </div>
      </div>

      {error ? <div className="cc-alert">{error}</div> : null}

      {lockedByOther ? (
        <div className="cc-alert cc-alert-warn" role="status">
          <span>
            <strong>
              {item.lockedByOperatorName ?? t('caseDetail.lockBanner.nameFallback')}
            </strong>{' '}
            {t('caseDetail.lockBanner.body', {
              since: item.lockedAtUtc
                ? t('caseDetail.lockBanner.since', { time: formatTime(item.lockedAtUtc) })
                : '',
            })}
          </span>
        </div>
      ) : null}

      <div className="cc-case-layout">
        <aside className="cc-rail cc-rail-left">
          <section className="cc-card cc-rail-card cc-context-card">
            <h2>{t('caseDetail.context.title')}</h2>
            <div className="cc-context-client">
              <strong>
                {item.firstName} {item.lastName}
              </strong>
              <a className="cc-phone" href={`tel:${item.phone}`}>
                {item.phone}
              </a>
              <span className="cc-muted">
                {item.address ?? t('caseDetail.context.addressMissing')}
              </span>
            </div>

            <div className="cc-context-claim">
              {item.claimStatus === 'Open' ? (
                <span className="cc-badge cc-badge-ok">
                  ● {item.claimNumber ?? t('caseDetail.context.claimOpen')}
                </span>
              ) : (
                <span className="cc-badge cc-badge-warn">
                  {t('caseDetail.context.claimNotOpen')}
                </span>
              )}
              <span className="cc-muted">
                {t('queue.claim.level', { level: item.claimLevel })}
              </span>
            </div>

            <dl>
              <dt>{t('caseDetail.context.company')}</dt>
              <dd>{item.insuranceCode}</dd>
              <dt>{t('caseDetail.context.claimNumber')}</dt>
              <dd>{item.claimNumber ?? t('caseDetail.context.noneYet')}</dd>
              <dt>{t('caseDetail.context.claimType')}</dt>
              <dd>{item.claimType ?? t('common.dash')}</dd>
              <dt>{t('caseDetail.context.plate')}</dt>
              <dd>{item.plate ?? t('common.dash')}</dd>
              <dt>{t('caseDetail.context.state')}</dt>
              <dd>{caseStateLabel(item.state)}</dd>
              <dt>{t('caseDetail.context.outcome')}</dt>
              <dd>
                {item.outcome ? outcomeLabel(item.outcome) : t('caseDetail.context.noneYet')}
              </dd>
            </dl>

            <p className="cc-rail-label">
              {t('caseDetail.context.callHistory', {
                current: item.attemptCount,
                max: item.maxAttempts,
              })}
            </p>
            {allCalls.length === 0 ? (
              <p className="cc-muted cc-small-text">{t('caseDetail.context.noCalls')}</p>
            ) : (
              allCalls.slice(0, RECENT_CALLS_LIMIT).map((call) => (
                <p key={call.id} className="cc-history-line">
                  <span aria-hidden="true">{call.direction === 'Outbound' ? '↗' : '↙'}</span>{' '}
                  {directionLabel(call.direction)} · {formatDateTime(call.startedAtUtc)} ·{' '}
                  {call.disposition
                    ? callDispositionLabel(call.disposition)
                    : callStatusLabel(call.status)}
                </p>
              ))
            )}

            <p className="cc-rail-label">{t('caseDetail.context.documents')}</p>
            <p className="cc-muted cc-small-text">{t('caseDetail.context.noAttachments')}</p>
          </section>
        </aside>

        <div className="cc-case-center">
          <section className="cc-card cc-action-card">
            <div className="cc-action-head">
              <div>
                <h2>
                  {t('caseDetail.actionCard.title', {
                    name: `${item.firstName} ${item.lastName}`,
                  })}
                </h2>
                <p className="cc-muted">
                  {t('caseDetail.actionCard.fromExtension', {
                    extension: me?.extension ?? t('common.dash'),
                    insurance: item.insuranceCode,
                  })}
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
                  {busy ? t('caseDetail.actions.inCall') : t('caseDetail.actions.call')}
                </button>
                <button
                  type="button"
                  className="cc-secondary"
                  onClick={() => openWrapUp()}
                  disabled={readOnly || hasOutcome}
                >
                  {t('caseDetail.actions.wrapUp')}
                </button>
              </div>
            </div>
            <p className="cc-muted cc-action-hint">
              {callBlockedReason ?? t('caseDetail.actionCard.hint')}
            </p>
          </section>

          <section className="cc-card cc-summary-card">
            <p className="cc-rail-label">{t('caseDetail.summary.label')}</p>
            <p>
              {t('caseDetail.summary.text', {
                priority: priorityLabel(item.priority).toLowerCase(),
                due: formatDue(item.dueAtUtc),
                workshop: item.workshopName
                  ? item.workshopDistanceKm !== null
                    ? t('caseDetail.summary.workshop', {
                        name: item.workshopName,
                        distance: item.workshopDistanceKm,
                      })
                    : t('caseDetail.summary.workshopNoDistance', { name: item.workshopName })
                  : '',
              })}
            </p>
          </section>

          {item.outcome === 'Channeled' ? (
            <section className="cc-card cc-claim-card">
              {item.claimStatus === 'Open' ? (
                <>
                  <p className="cc-rail-label">{t('caseDetail.claim.channeledOpen')}</p>
                  <p>
                    <strong>{item.claimNumber}</strong>
                    {item.workshopName ? ` · ${item.workshopName}` : ''}
                  </p>
                  <p className="cc-muted cc-small-text">
                    {t('caseDetail.claim.job', {
                      job: String(item.id).padStart(JOB_NUMBER_PAD, '0'),
                    })}
                  </p>
                </>
              ) : (
                <>
                  <p className="cc-rail-label">{t('caseDetail.claim.channeledWaiting')}</p>
                  <p className="cc-muted cc-small-text">{t('caseDetail.claim.waitingHint')}</p>
                  <form className="cc-claim-form" onSubmit={handleOpenClaim}>
                    <input
                      value={claimDraft}
                      onChange={(event) => setClaimDraft(event.target.value)}
                      placeholder={t('caseDetail.claim.claimNumberPlaceholder')}
                      maxLength={MAX_CLAIM_NUMBER_LENGTH}
                      disabled={claimSaving || lockedByOther}
                    />
                    <button
                      type="submit"
                      className="cc-primary cc-small"
                      disabled={claimSaving || lockedByOther || !claimDraft.trim()}
                    >
                      {claimSaving ? t('common.saving') : t('caseDetail.claim.openClaim')}
                    </button>
                  </form>
                  {claimError ? <div className="cc-alert">{claimError}</div> : null}
                </>
              )}
            </section>
          ) : item.outcome ? (
            <section className="cc-card cc-claim-card">
              <p className="cc-rail-label">{t('caseDetail.claim.finalOutcome')}</p>
              <p>
                <strong>{outcomeLabel(item.outcome)}</strong>
                {item.outcomeSubstate ? ` · ${item.outcomeSubstate}` : ''}
              </p>
              <p className="cc-muted cc-small-text">{t('caseDetail.claim.closed')}</p>
            </section>
          ) : null}

          <section className="cc-card cc-recent-card">
            <p className="cc-rail-label">{t('caseDetail.recent.title')}</p>
            {lastCall === null && lastNote === null ? (
              <p className="cc-muted">{t('caseDetail.recent.empty')}</p>
            ) : (
              <ul className="cc-recent-list">
                {lastCall ? (
                  <li>
                    {t('caseDetail.recent.lastCall', {
                      date: formatDateTime(lastCall.startedAtUtc),
                      status: lastCall.disposition
                        ? callDispositionLabel(lastCall.disposition)
                        : callStatusLabel(lastCall.status),
                    })}
                  </li>
                ) : null}
                {lastNote ? (
                  <li>
                    {t('caseDetail.recent.lastNote', {
                      visibility: noteVisibilityLabel(lastNote.visibility),
                      date: formatDateTime(lastNote.createdAtUtc),
                    })}
                  </li>
                ) : null}
              </ul>
            )}
          </section>
        </div>

        <aside className="cc-rail cc-rail-right">
          <section className="cc-card cc-rail-card">
            <h2>{t('caseDetail.levers.title')}</h2>
            <p className="cc-muted cc-small-text">{t('caseDetail.levers.empty')}</p>
          </section>

          <section className="cc-card cc-rail-card cc-diary">
            <h2>{t('caseDetail.diary.title')}</h2>

            <div className="cc-note-toggle" role="group" aria-label={t('caseDetail.diary.typeAria')}>
              <button
                type="button"
                className={noteVisibility === 'Internal' ? 'is-active' : ''}
                aria-pressed={noteVisibility === 'Internal'}
                onClick={() => setNoteVisibility('Internal')}
              >
                {t('caseDetail.diary.internal')}
              </button>
              <button
                type="button"
                className={noteVisibility === 'External' ? 'is-active' : ''}
                aria-pressed={noteVisibility === 'External'}
                onClick={() => setNoteVisibility('External')}
              >
                {t('caseDetail.diary.external')}
              </button>
            </div>
            <p className="cc-muted cc-note-hint">
              {readOnly
                ? t('caseDetail.diary.readOnly')
                : noteVisibility === 'Internal'
                  ? t('caseDetail.diary.internalHint')
                  : t('caseDetail.diary.externalHint')}
            </p>

            <form className="cc-note-form" onSubmit={handleAddNote}>
              <textarea
                value={noteDraft}
                onChange={(event) => setNoteDraft(event.target.value)}
                placeholder={t('caseDetail.diary.placeholder')}
                rows={3}
                maxLength={MAX_NOTE_LENGTH}
                disabled={savingNote || readOnly}
              />
              <div className="cc-note-form-actions">
                <span className="cc-muted">
                  {noteDraft.length}/{MAX_NOTE_LENGTH}
                </span>
                <button
                  type="submit"
                  className="cc-primary cc-small"
                  disabled={savingNote || readOnly || !noteDraft.trim()}
                >
                  {savingNote ? t('common.saving') : t('caseDetail.diary.add')}
                </button>
              </div>
            </form>

            {noteError ? <div className="cc-alert">{noteError}</div> : null}

            {notesLoading ? (
              <p className="cc-muted">{t('caseDetail.diary.loading')}</p>
            ) : notes.length === 0 ? (
              <p className="cc-muted cc-small-text">{t('caseDetail.diary.empty')}</p>
            ) : (
              <ul className="cc-notes">
                {notes.map((note) => {
                  const visibility = note.visibility as NoteVisibility;
                  return (
                    <li key={note.id} className="cc-note">
                      <div className="cc-note-meta">
                        <strong>
                          {note.authorOperatorId === me?.id
                            ? t('caseDetail.diary.authorYou', {
                                name: note.authorName ?? t('common.you'),
                              })
                            : (note.authorName ?? t('caseDetail.diary.operatorFallback'))}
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
                        {noteVisibilityLabel(visibility)}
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

      <h2 className="cc-section-title">{t('caseDetail.callsTitle')}</h2>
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
          callId={wrapUpCallId}
          onClose={() => {
            setWrapUpOpen(false);
            setWrapUpCallId(null);
          }}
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
