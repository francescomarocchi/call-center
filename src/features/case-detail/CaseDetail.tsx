import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { CallHistoryDialog, listCalls } from '../calls';
import { COCKPIT_HISTORY_SLOT_ID, useCockpitActionHost } from '../../shared/hooks/cockpitActions';
import { CaseAddressEditor } from './CaseAddressEditor';
import { CarbodyshopsPanel } from '../carbodyshops';
import { CaseDiaryDialog } from './CaseDiaryDialog';
import { CaseNoteList } from './CaseNoteList';
import { LicensePlate } from '../../shared/components';
import { NoticePortal } from '../../shared/components';
import { WrapUpDialog } from './WrapUpDialog';
import { errorMessage } from '../../shared/api';
import {
  getCase,
  listCaseNotes,
  openCase,
  releaseCase,
  setClaimNumber,
} from './api';
import { callWindowLabel, isCallWindowOpen } from '../../shared/lib/callWindow';
import { callbackBadgeTone, callbackUrgency, thresholdsFromMe } from '../agenda';
import {
  DEFAULT_MAX_ATTEMPTS,
  DEFAULT_PAGE_SIZE,
  JOB_NUMBER_PAD,
  MAX_CLAIM_NUMBER_LENGTH,
  MAX_FETCH_LIMIT,
  RECENT_CALLS_LIMIT,
} from '../../shared/lib/constants';
import {
  callDispositionLabel,
  callStatusLabel,
  callbackHint,
  callbackKindLabel,
  caseStateLabel,
  directionLabel,
  formatDateTime,
  formatDue,
  formatTime,
  noteVisibilityLabel,
  outcomeLabel,
  priorityLabel,
} from '../../shared/lib/labels';
import { samePhoneNumber } from '../../shared/lib/phone';
import { navigate } from '../../shared/lib/routing';
import { useEngineStore } from '../../shared/store';
import type { CallRecord, CaseItem, CaseNote } from '../../shared/types';

const CALLS_PAGE_SIZE = DEFAULT_PAGE_SIZE;
const CALLS_FETCH_LIMIT = MAX_FETCH_LIMIT;

type Props = {
  id: number;
};

export function CaseDetail({ id }: Props) {
  const { t } = useTranslation();
  const historyActionHost = useCockpitActionHost(COCKPIT_HISTORY_SLOT_ID);
  const me = useEngineStore((s) => s.me);
  const maxAttempts = me?.defaultMaxAttempts ?? DEFAULT_MAX_ATTEMPTS;
  const busy = useEngineStore((s) => s.incomingCall !== null || s.outboundCall !== null);
  const hangingUp = useEngineStore((s) => s.hangingUp);
  const startOutbound = useEngineStore((s) => s.startOutbound);
  const hangupCurrentCall = useEngineStore((s) => s.hangupCurrentCall);
  const linkCallCase = useEngineStore((s) => s.linkCallCase);
  const incomingCall = useEngineStore((s) => s.incomingCall);
  const outboundCall = useEngineStore((s) => s.outboundCall);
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
  const [historyOpen, setHistoryOpen] = useState(false);
  const [diaryOpen, setDiaryOpen] = useState(false);
  const [claimDraft, setClaimDraft] = useState('');
  const [claimSaving, setClaimSaving] = useState(false);
  const [claimError, setClaimError] = useState<string | null>(null);
  const [notes, setNotes] = useState<CaseNote[]>([]);
  const [notesLoading, setNotesLoading] = useState(true);
  const loadSeq = useRef(0);

  const load = useCallback(async () => {
    const seq = ++loadSeq.current;
    setError(null);
    try {
      const base = await getCase(id);
      if (seq !== loadSeq.current) {
        return;
      }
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
          if (seq !== loadSeq.current) {
            return;
          }
          fresh = await getCase(id);
        }
      }

      if (seq !== loadSeq.current) {
        return;
      }
      setItem(fresh);
      setNotFound(false);
    } catch (loadError) {
      if (seq !== loadSeq.current) {
        return;
      }
      setNotFound(true);
      setError(errorMessage(loadError));
    } finally {
      if (seq === loadSeq.current) {
        setLoading(false);
      }
    }
  }, [id, me?.id]);

  useEffect(() => {
    setLoading(true);
    void load();
    return () => {
      // Invalidate this effect's in-flight load (StrictMode's first effect,
      // route changes/unmounts) before it can issue the openCase mutation.
      loadSeq.current += 1;
    };
  }, [load]);

  useEffect(() => {
    const refresh = () => void load();
    window.addEventListener('cc:agenda-changed', refresh);
    return () => window.removeEventListener('cc:agenda-changed', refresh);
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

    listCaseNotes(id)
      .then((items) => {
        if (active) {
          setNotes(items);
        }
      })
      .catch((loadError) => {
        if (active) {
          setError(errorMessage(loadError));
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
  const activeCallOnCase =
    incomingCall?.caseId === item.id ||
    outboundCall?.caseId === item.id ||
    allCalls.some(
      (call) =>
        call.status === 'Dialing' ||
        call.status === 'Ringing' ||
        call.status === 'Active' ||
        call.status === 'Held',
    );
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
          : item.attemptCount >= maxAttempts
            ? t('caseDetail.block.maxAttempts')
            : !isCallWindowOpen(me?.callWindow)
              ? t('caseDetail.block.outsideWindow', {
                  window: callWindowLabel(me?.callWindow),
                })
              : null;
  const canCall = callBlockedReason === null;
  const incomingRinging =
    incomingCall !== null &&
    incomingCall.status !== 'Active' &&
    incomingCall.status !== 'Held';
  const hangUpLabel = incomingRinging
    ? t('caseDetail.actions.rejectCall')
    : t('caseDetail.actions.endCall');
  const hangUpHint = incomingRinging
    ? t('caseDetail.actions.rejectCallHint')
    : t('caseDetail.actions.endCallHint');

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

  const callbackThresholds = thresholdsFromMe(me);
  const recallUrgency = item.callbackAtUtc
    ? callbackUrgency(item.callbackAtUtc, Date.now(), callbackThresholds)
    : null;

  function openRecallAgenda() {
    window.dispatchEvent(
      new CustomEvent('cc:open-agenda', {
        detail: { caseId: item!.id, callbackId: item!.callbackId },
      }),
    );
  }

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
      // Keep the case locked while its call is still live. The operator can
      // leave the screen, but another operator must not take the case over.
      if (item!.lockedByOperatorId === me?.id && !activeCallOnCase) {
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

  function handleCaseUpdated(updated: CaseItem) {
    setItem(updated);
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

  function handleAddNote(note: CaseNote) {
    setNotes((current) => [note, ...current]);
  }

  return (
    <div className="cc-case-page">
      <div className="cc-detail-head">
        <div>
          <button
            type="button"
            className="cc-link cc-back-link"
            onClick={() => void handleRelease(true)}
            disabled={releasing}
          >
            {t(
              lockedByMe && !activeCallOnCase
                ? 'caseDetail.releaseAndBack'
                : 'caseDetail.back',
            )}
          </button>
          <h1>
            <span className="cc-mono">{item.externalRef ?? `#${item.id}`}</span>{' '}
            <span
              className={item.priority === 'High' ? 'cc-badge cc-badge-danger' : 'cc-badge'}
            >
              {priorityLabel(item.priority)}
            </span>{' '}
            <span
              className={`cc-badge ${stateTone(
                item.state,
                callbackBadgeTone(
                  item.state === 'ToCallBack' ? recallUrgency : null,
                ),
              )}`}
            >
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

      <NoticePortal>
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
      </NoticePortal>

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
              <CaseAddressEditor
                caseItem={item}
                readOnly={readOnly}
                onUpdated={handleCaseUpdated}
              />
            </div>

            <div className="cc-context-claim">
              {item.claimStatus === 'Open' ? (
                <span className="cc-badge cc-badge-ok">
                  ● {item.claimNumber ? (
                    <span className="cc-mono">{item.claimNumber}</span>
                  ) : (
                    t('caseDetail.context.claimOpen')
                  )}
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
              <dd>
                {item.claimNumber ? (
                  <span className="cc-mono">{item.claimNumber}</span>
                ) : (
                  t('caseDetail.context.noneYet')
                )}
              </dd>
              <dt>{t('caseDetail.context.claimType')}</dt>
              <dd>{item.claimType ?? t('common.dash')}</dd>
              <dt>{t('caseDetail.context.plate')}</dt>
              <dd>
                {item.plate ? (
                  <LicensePlate value={item.plate} size="sm" />
                ) : (
                  t('common.dash')
                )}
              </dd>
              <dt>{t('caseDetail.context.state')}</dt>
              <dd>{caseStateLabel(item.state)}</dd>
              <dt>{t('caseDetail.context.outcome')}</dt>
              <dd>
                {item.outcome ? outcomeLabel(item.outcome) : t('caseDetail.context.noneYet')}
              </dd>
              <dt>{t('caseDetail.context.attempts')}</dt>
              <dd className="cc-mono">
                {t('caseDetail.context.attemptsValue', {
                  current: item.attemptCount,
                  max: maxAttempts,
                })}
              </dd>
            </dl>

            <div className="cc-context-recent">
              <p className="cc-rail-label">{t('caseDetail.context.recentCalls')}</p>
              {allCalls.length === 0 ? (
                <p className="cc-muted cc-small-text">{t('caseDetail.context.noCalls')}</p>
              ) : (
                allCalls.slice(0, RECENT_CALLS_LIMIT).map((call) => (
                  <p
                    key={call.id}
                    className="cc-history-line"
                    title={`${directionLabel(call.direction)} · ${formatDateTime(call.startedAtUtc)} · ${
                      call.disposition
                        ? callDispositionLabel(call.disposition)
                        : callStatusLabel(call.status)
                    }`}
                  >
                    <span aria-hidden="true">{call.direction === 'Outbound' ? '↗' : '↙'}</span>{' '}
                    <span className="cc-mono">{formatDateTime(call.startedAtUtc)}</span>
                    <small>
                      {' · '}
                      {call.disposition
                        ? callDispositionLabel(call.disposition)
                        : callStatusLabel(call.status)}
                    </small>
                  </p>
                ))
              )}
            </div>

            <div className="cc-context-documents">
              <p className="cc-rail-label">{t('caseDetail.context.documents')}</p>
              <p className="cc-muted cc-small-text">{t('caseDetail.context.noAttachments')}</p>
            </div>
          </section>

          <section className="cc-card cc-rail-card cc-activity-card">
            <h2>{t('caseDetail.recent.title')}</h2>
            {lastCall === null && lastNote === null ? (
              <p className="cc-muted cc-small-text">{t('caseDetail.recent.empty')}</p>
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
        </aside>

        <div className="cc-case-workspace">
          <div className="cc-workspace-top">
          <section className="cc-card cc-action-card">
            <div className="cc-action-stack">
              {busy ? (
                <button
                  type="button"
                  className="cc-call-button cc-hangup-button"
                  onClick={() => void hangupCurrentCall()}
                  disabled={hangingUp}
                  aria-busy={hangingUp}
                  title={hangUpHint}
                >
                  <PhoneOffIcon />
                  <span>
                    {hangingUp
                      ? t('caseDetail.actions.endingCall')
                      : hangUpLabel}
                  </span>
                </button>
              ) : (
                <button
                  type="button"
                  className="cc-primary cc-call-button"
                  onClick={() => void startOutbound(item)}
                  disabled={!canCall}
                  title={callBlockedReason ?? undefined}
                >
                  {t('caseDetail.actions.callCustomer', {
                    name: `${item.firstName} ${item.lastName}`,
                    phone: item.phone,
                  })}
                </button>
              )}

              <button
                type="button"
                className="cc-secondary cc-wrapup-button"
                onClick={() => openWrapUp()}
                disabled={readOnly || hasOutcome}
              >
                {t('caseDetail.actions.wrapUp')}
              </button>
            </div>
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
                        distance: formatKm(item.workshopDistanceKm),
                      })
                    : t('caseDetail.summary.workshopNoDistance', { name: item.workshopName })
                  : '',
              })}
            </p>
          </section>
          </div>

          <div className="cc-workspace-middle">
          {!closed ? (
            <CarbodyshopsPanel
              caseItem={item}
              readOnly={readOnly}
              onCaseUpdated={handleCaseUpdated}
            />
          ) : item.workshopName || item.appointmentStartUtc ? (
            <section className="cc-card cc-shop-summary-card">
              <p className="cc-rail-label">{t('carbodyshops.selected')}</p>
              <p>
                <strong>{item.workshopName}</strong>
                {item.workshopAddress ? ` · ${item.workshopAddress}` : ''}
              </p>
              <p className="cc-muted cc-small-text">
                {item.workshopDistanceKm !== null ? (
                  <span className="cc-mono">
                    {t('carbodyshops.distanceValue', {
                      distance: formatKm(item.workshopDistanceKm),
                    })}
                  </span>
                ) : null}
                {item.workshopDurationMinutes !== null ? (
                  <>
                    {' · '}
                    <span className="cc-mono">
                      {t('carbodyshops.durationValue', {
                        minutes: item.workshopDurationMinutes,
                      })}
                    </span>
                  </>
                ) : null}
                {item.appointmentStartUtc ? (
                  <>
                    {' · '}
                    {t('carbodyshops.appointment')}:{' '}
                    <span className="cc-mono">
                      {formatAppointment(
                        item.appointmentStartUtc,
                        item.appointmentEndUtc,
                      )}
                    </span>
                  </>
                ) : null}
              </p>
            </section>
          ) : null}

          {item.callbackAtUtc ? (
            <section className={`cc-card cc-recall-card is-${recallUrgency ?? 'calm'}`}>
              <div className="cc-recall-head">
                <p className="cc-rail-label">{t('caseDetail.recall.label')}</p>
                <div className="cc-recall-head-actions">
                  <span
                    className={`cc-badge ${
                      item.callbackKind === 'Agreed' ? 'cc-badge-warn' : 'cc-badge-info'
                    }`}
                  >
                    {callbackKindLabel(item.callbackKind)}
                  </span>
                  <button
                    type="button"
                    className="cc-link"
                    onClick={openRecallAgenda}
                    disabled={!item.callbackId}
                  >
                    {t('caseDetail.recall.edit')}
                  </button>
                </div>
              </div>
              <p className="cc-recall-when">
                <strong className="cc-mono">{formatDue(item.callbackAtUtc)}</strong>
                <span className="cc-muted cc-mono">{callbackHint(item.callbackAtUtc)}</span>
              </p>
              <div className="cc-recall-note">
                <span className="cc-muted">{t('caseDetail.recall.note')}</span>
                {item.callbackNote ? (
                  <p>{item.callbackNote}</p>
                ) : (
                  <p className="cc-muted cc-small-text">{t('caseDetail.recall.noNote')}</p>
                )}
              </div>
            </section>
          ) : null}

          {item.outcome === 'Channeled' ? (
            <section className="cc-card cc-claim-card">
              {item.claimStatus === 'Open' ? (
                <>
                  <p className="cc-rail-label">{t('caseDetail.claim.channeledOpen')}</p>
                  <p>
                    <strong className="cc-mono">{item.claimNumber}</strong>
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
                      className="cc-input-mono"
                      value={claimDraft}
                      onChange={(event) => setClaimDraft(event.target.value)}
                      placeholder={t('caseDetail.claim.claimNumberPlaceholder')}
                      maxLength={MAX_CLAIM_NUMBER_LENGTH}
                      disabled={claimSaving || readOnly}
                    />
                    <button
                      type="submit"
                      className="cc-primary cc-small"
                      disabled={claimSaving || readOnly || !claimDraft.trim()}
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
          </div>

          <aside className="cc-rail cc-rail-right cc-workspace-diary">
            <section className="cc-card cc-rail-card cc-diary">
              <div className="cc-diary-head">
                <h2>{t('caseDetail.diary.title')}</h2>
                {notes.length > 0 ? (
                  <span className="cc-badge cc-mono">{notes.length}</span>
                ) : null}
              </div>

              <div
                className={`cc-diary-notes${
                  !notesLoading && notes.length === 0 ? ' is-empty' : ''
                }`}
              >
                {notesLoading ? (
                  <p className="cc-muted">{t('caseDetail.diary.loading')}</p>
                ) : (
                  <CaseNoteList
                    notes={notes}
                    meId={me?.id ?? null}
                    compact
                  />
                )}
              </div>

              <div className="cc-diary-actions">
                <button
                  type="button"
                  className="cc-primary cc-small"
                  onClick={() => setDiaryOpen(true)}
                  disabled={readOnly}
                >
                  {t('caseDetail.diary.add')}
                </button>
                <button
                  type="button"
                  className="cc-link"
                  onClick={() => setDiaryOpen(true)}
                >
                  {t('caseDetail.diary.open')}
                </button>
              </div>
            </section>
          </aside>
        </div>
      </div>

      {historyActionHost
        ? createPortal(
            <button
              type="button"
              className="cc-cockpit-action"
              aria-label={t('caseDetail.history.open')}
              title={t('caseDetail.history.open')}
              onClick={() => setHistoryOpen(true)}
            >
              <CallHistoryIcon />
              <span className="cc-cockpit-action-label">
                {t('caseDetail.history.open')}
              </span>
              {allCalls.length > 0 ? (
                <span className="cc-cockpit-action-badge cc-mono">{allCalls.length}</span>
              ) : null}
            </button>,
            historyActionHost,
          )
        : null}

      <CallHistoryDialog
        open={historyOpen}
        records={calls}
        loading={loadingCalls}
        page={callsPage}
        total={allCalls.length}
        pageSize={CALLS_PAGE_SIZE}
        onPageChange={setCallsPage}
        onClose={() => setHistoryOpen(false)}
      />

      <CaseDiaryDialog
        open={diaryOpen}
        caseId={item.id}
        notes={notes}
        loading={notesLoading}
        readOnly={readOnly}
        meId={me?.id ?? null}
        onCreated={handleAddNote}
        onClose={() => setDiaryOpen(false)}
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
    </div>
  );
}

function stateTone(state: string, callbackTone: string): string {
  switch (state) {
    case 'ToCallBack':
      return callbackTone;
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

function formatKm(value: number): string {
  return Number.isInteger(value) ? String(value) : value.toFixed(1);
}

function formatAppointment(startIso: string, endIso: string | null): string {
  const start = new Date(startIso);
  const day = new Intl.DateTimeFormat(undefined, {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
  }).format(start);
  const time = new Intl.DateTimeFormat(undefined, {
    hour: '2-digit',
    minute: '2-digit',
  });
  return endIso
    ? `${day}, ${time.format(start)}–${time.format(new Date(endIso))}`
    : `${day}, ${time.format(start)}`;
}

function PhoneOffIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="18"
      height="18"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M10.68 13.31a16 16 0 0 0 3.41 2.6l1.27-1.27a2 2 0 0 1 2.11-.45c.91.33 1.85.56 2.81.69A2 2 0 0 1 22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.42 19.42 0 0 1-3.33-2.67m-2.67-3.34a19.79 19.79 0 0 1-3.07-8.63A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91" />
      <line x1="2" x2="22" y1="2" y2="22" />
    </svg>
  );
}

function CallHistoryIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="20"
      height="20"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.8"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M3 12a9 9 0 1 0 3-6.7" />
      <path d="M3 4v5h5" />
      <path d="M12 7v5l3 2" />
    </svg>
  );
}
