import { type FormEvent, useEffect, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { errorCode, errorMessage, errorStatus } from '../../shared/api';
import { wrapUpCase } from './api';
import type { WrapUpOutcome, WrapUpPayload, WrapUpReason, WrapUpSummary } from './api';
import { DEFAULT_MAX_ATTEMPTS, MAX_NOTE_LENGTH } from '../../shared/lib/constants';
import { useEngineStore } from '../../shared/store';
import type { CaseItem } from '../../shared/types';

const SUMMARIES: Array<{ id: WrapUpSummary; titleKey: string; hintKey: string }> = [
  {
    id: 'DecisionTaken',
    titleKey: 'wrapUp.summaries.decisionTaken',
    hintKey: 'wrapUp.summaries.decisionTakenHint',
  },
  {
    id: 'CallbackAgreed',
    titleKey: 'wrapUp.summaries.callbackAgreed',
    hintKey: 'wrapUp.summaries.callbackAgreedHint',
  },
  {
    id: 'NotReached',
    titleKey: 'wrapUp.summaries.notReached',
    hintKey: 'wrapUp.summaries.notReachedHint',
  },
];

const REASONS: Array<{ id: WrapUpReason; labelKey: string }> = [
  { id: 'NoAnswer', labelKey: 'wrapUp.notReached.reasons.noAnswer' },
  { id: 'Busy', labelKey: 'wrapUp.notReached.reasons.busy' },
  { id: 'WrongNumber', labelKey: 'wrapUp.notReached.reasons.wrongNumber' },
];

const OUTCOMES: Array<{ id: WrapUpOutcome; titleKey: string; hintKey: string }> = [
  {
    id: 'Channeled',
    titleKey: 'wrapUp.outcomes.channeled',
    hintKey: 'wrapUp.outcomes.channeledHint',
  },
  {
    id: 'NotChanneled',
    titleKey: 'wrapUp.outcomes.notChanneled',
    hintKey: 'wrapUp.outcomes.notChanneledHint',
  },
  {
    id: 'NotChannelable',
    titleKey: 'wrapUp.outcomes.notChannelable',
    hintKey: 'wrapUp.outcomes.notChannelableHint',
  },
];

type SubstateOption = { value: string; labelKey: string };

const SUBSTATES: Record<'NotChanneled' | 'NotChannelable', SubstateOption[]> = {
  NotChanneled: [
    {
      value: 'Cliente ha rifiutato',
      labelKey: 'wrapUp.substate.notChanneled.refused',
    },
    {
      value: 'Prezzo non competitivo',
      labelKey: 'wrapUp.substate.notChanneled.price',
    },
    {
      value: 'Ha già una carrozzeria',
      labelKey: 'wrapUp.substate.notChanneled.hasWorkshop',
    },
    { value: 'Altro', labelKey: 'wrapUp.substate.notChanneled.other' },
  ],
  NotChannelable: [
    {
      value: 'Tipo sinistro non idoneo',
      labelKey: 'wrapUp.substate.notChannelable.wrongType',
    },
    {
      value: 'Veicolo non assicurato',
      labelKey: 'wrapUp.substate.notChannelable.uninsured',
    },
    { value: 'Fuori zona', labelKey: 'wrapUp.substate.notChannelable.outsideArea' },
    { value: 'Altro', labelKey: 'wrapUp.substate.notChannelable.other' },
  ],
};

type Props = {
  caseItem: CaseItem;
  callId?: number | null;
  onClose: () => void;
  onSaved: (updated: CaseItem) => void;
};

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function toLocalInput(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(
    date.getHours(),
  )}:${pad(date.getMinutes())}`;
}

function nextHour(): string {
  const date = new Date();
  date.setMinutes(0, 0, 0);
  date.setHours(date.getHours() + 1);
  return toLocalInput(date);
}

function formatAppointmentRange(startIso: string, endIso: string | null): string {
  const start = new Date(startIso);
  const day = new Intl.DateTimeFormat(undefined, {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
  }).format(start);
  const time = new Intl.DateTimeFormat(undefined, {
    hour: '2-digit',
    minute: '2-digit',
  });
  return endIso
    ? `${day}, ${time.format(start)}–${time.format(new Date(endIso))}`
    : `${day}, ${time.format(start)}`;
}

function formatKm(value: number): string {
  return Number.isInteger(value) ? String(value) : value.toFixed(1);
}

export function WrapUpDialog({ caseItem, callId = null, onClose, onSaved }: Props) {
  const me = useEngineStore((s) => s.me);
  const maxAttempts = me?.defaultMaxAttempts ?? DEFAULT_MAX_ATTEMPTS;
  const { t } = useTranslation();
  const [summary, setSummary] = useState<WrapUpSummary>('DecisionTaken');
  const [outcome, setOutcome] = useState<WrapUpOutcome>('Channeled');
  const [substate, setSubstate] = useState('');
  const [reason, setReason] = useState<WrapUpReason>('NoAnswer');
  const [note, setNote] = useState('');
  const [callbackLocal, setCallbackLocal] = useState('');
  const [callbackNote, setCallbackNote] = useState('');
  const [claimNumber, setClaimNumber] = useState(caseItem.claimNumber ?? '');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const claimAlreadyOpen = caseItem.claimStatus === 'Open';

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !saving) {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose, saving]);

  useEffect(() => {
    if (summary === 'CallbackAgreed') {
      setCallbackLocal((current) => current || nextHour());
    } else {
      setCallbackLocal('');
    }
  }, [summary]);

  useEffect(() => {
    if (summary !== 'DecisionTaken' || outcome === 'Channeled') {
      setSubstate('');
    }
  }, [summary, outcome]);

  useEffect(() => {
    if (summary === 'DecisionTaken') {
      setCallbackNote('');
    }
  }, [summary]);

  const substateRequired =
    summary === 'DecisionTaken' && outcome !== 'Channeled' && !substate.trim();
  const callbackRequired = summary === 'CallbackAgreed' && !callbackLocal;
  const hasAppointmentSelection = Boolean(
    caseItem.carbodyshopId &&
      caseItem.appointmentStartUtc &&
      caseItem.appointmentEndUtc &&
      caseItem.appointmentSlotKey,
  );
  const channeledNeedsSelection =
    summary === 'DecisionTaken' && outcome === 'Channeled' && !hasAppointmentSelection;
  const channeledStale =
    summary === 'DecisionTaken' && outcome === 'Channeled' && caseItem.workshopSelectionStale;
  const canSave =
    !saving &&
    !substateRequired &&
    !callbackRequired &&
    !channeledNeedsSelection &&
    !channeledStale;

  const actions: string[] = [];
  if (summary === 'DecisionTaken') {
    if (outcome === 'Channeled') {
      actions.push(t('wrapUp.automaticActions.channeledState'));
      actions.push(
        claimNumber.trim()
          ? t('wrapUp.automaticActions.channeledOpenClaim')
          : t('wrapUp.automaticActions.channeledWaiting'),
      );
      actions.push(t('wrapUp.automaticActions.channeledSimulated'));
    } else {
      actions.push(t('wrapUp.automaticActions.closesCase'));
      actions.push(t('wrapUp.automaticActions.noClaimEmail'));
    }
  } else if (summary === 'CallbackAgreed') {
    actions.push(t('wrapUp.automaticActions.callbackQueue'));
    actions.push(t('wrapUp.automaticActions.callbackSimulated'));
  } else {
    actions.push(t('wrapUp.automaticActions.notReachedAttempt'));
    actions.push(t('wrapUp.automaticActions.notReachedState'));
    if (caseItem.attemptCount + 1 >= maxAttempts) {
      actions.push(t('wrapUp.automaticActions.notReachedLast'));
    }
  }

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (!canSave) {
      return;
    }

    const payload: WrapUpPayload = {
      summary,
      summaryNote: note.trim() || null,
      summaryReason: summary === 'NotReached' ? reason : null,
      outcome: summary === 'DecisionTaken' ? outcome : null,
      outcomeSubstate:
        summary === 'DecisionTaken' && outcome !== 'Channeled' ? substate : null,
      callbackAtUtc:
        (summary === 'CallbackAgreed' || summary === 'NotReached') && callbackLocal
          ? new Date(callbackLocal).toISOString()
          : null,
      callbackNote:
        summary === 'CallbackAgreed' || summary === 'NotReached'
          ? callbackNote.trim() || null
          : null,
      appointmentAtUtc: null,
      claimNumber:
        summary === 'DecisionTaken' && outcome === 'Channeled' && !claimAlreadyOpen
          ? claimNumber.trim() || null
          : null,
      callId,
    };

    setSaving(true);
    setError(null);
    try {
      const updated = await wrapUpCase(caseItem.id, payload);
      onSaved(updated);
    } catch (saveError) {
      if (errorStatus(saveError) === 409 && errorCode(saveError) === 'slot_overlap') {
        setError(t('carbodyshops.errors.slotConflict'));
      } else {
        setError(errorMessage(saveError));
      }
    } finally {
      setSaving(false);
    }
  }

  return createPortal(
    <div
      className="cc-prompt-backdrop"
      role="presentation"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && !saving) {
          onClose();
        }
      }}
    >
      <form
        className="cc-prompt cc-wrapup"
        role="dialog"
        aria-modal="true"
        aria-labelledby="wrapup-title"
        onSubmit={handleSubmit}
      >
        <header className="cc-wrapup-head">
          <p className="cc-prompt-head">{t('wrapUp.title')}</p>
          <h2 id="wrapup-title">
            {caseItem.lastName} {caseItem.firstName} ·{' '}
            <span className="cc-mono">{caseItem.externalRef ?? `#${caseItem.id}`}</span>
          </h2>
        </header>

        <div className="cc-wrapup-body">
          <section>
            <p className="cc-rail-label">{t('wrapUp.summaryLabel')}</p>
            <div className="cc-choice-list">
              {SUMMARIES.map((option) => (
                <label
                  key={option.id}
                  className={
                    summary === option.id ? 'cc-choice is-active' : 'cc-choice'
                  }
                >
                  <input
                    type="radio"
                    name="summary"
                    value={option.id}
                    checked={summary === option.id}
                    onChange={() => setSummary(option.id)}
                  />
                  <span>
                    <strong>{t(option.titleKey)}</strong>
                    <span>{t(option.hintKey)}</span>
                  </span>
                </label>
              ))}
            </div>
          </section>

          {summary === 'DecisionTaken' ? (
            <section>
              <p className="cc-rail-label">{t('wrapUp.outcomeLabel')}</p>
              <div className="cc-choice-list">
                {OUTCOMES.map((option) => (
                  <label
                    key={option.id}
                    className={outcome === option.id ? 'cc-choice is-active' : 'cc-choice'}
                  >
                    <input
                      type="radio"
                      name="outcome"
                      value={option.id}
                      checked={outcome === option.id}
                      onChange={() => setOutcome(option.id)}
                    />
                    <span>
                      <strong>
                        {t(option.titleKey)}
                        {option.id === 'Channeled'
                          ? claimAlreadyOpen
                            ? t('wrapUp.claimAlreadyOpen')
                            : t('wrapUp.claimWaiting')
                          : ''}
                      </strong>
                      <span>{t(option.hintKey)}</span>
                    </span>
                  </label>
                ))}
              </div>

              {outcome !== 'Channeled' ? (
                <label className="cc-field">
                  <span>{t('wrapUp.substate.label')}</span>
                  <select
                    value={substate}
                    onChange={(event) => setSubstate(event.target.value)}
                  >
                    <option value="">{t('wrapUp.substate.placeholder')}</option>
                    {SUBSTATES[outcome].map((option) => (
                      <option key={option.value} value={option.value}>
                        {t(option.labelKey)}
                      </option>
                    ))}
                  </select>
                </label>
              ) : null}

              {outcome === 'Channeled' ? (
                <>
                  <div className="cc-wrapup-appointment">
                    <p className="cc-rail-label">{t('wrapUp.appointment')}</p>
                    {hasAppointmentSelection ? (
                      <>
                        <p>
                          <strong>{caseItem.workshopName}</strong>
                          {caseItem.workshopAddress ? ` · ${caseItem.workshopAddress}` : ''}
                        </p>
                        <p className="cc-muted cc-small-text cc-mono">
                          {caseItem.appointmentStartUtc
                            ? formatAppointmentRange(
                                caseItem.appointmentStartUtc,
                                caseItem.appointmentEndUtc,
                              )
                            : ''}
                          {caseItem.workshopDistanceKm !== null
                            ? ` · ${formatKm(caseItem.workshopDistanceKm)} km`
                            : ''}
                          {caseItem.workshopDurationMinutes !== null
                            ? ` · ${caseItem.workshopDurationMinutes} min`
                            : ''}
                        </p>
                        <p className="cc-muted cc-small-text">
                          {t('wrapUp.channeledChangeHint')}
                        </p>
                        {caseItem.workshopSelectionStale ? (
                          <div className="cc-alert cc-alert-warn">
                            {t('caseDetail.address.staleSelection')}
                          </div>
                        ) : null}
                      </>
                    ) : (
                      <div className="cc-alert cc-alert-warn">
                        {t('wrapUp.channeledNoSelection')}
                      </div>
                    )}
                  </div>
                  <div className="cc-wrapup-grid">
                    <label className="cc-field">
                      <span>
                        {claimAlreadyOpen
                          ? t('wrapUp.claimNumber.alreadyOpen')
                          : t('wrapUp.claimNumber.optional')}
                      </span>
                      <input
                        className="cc-input-mono"
                        value={claimAlreadyOpen ? (caseItem.claimNumber ?? '') : claimNumber}
                        onChange={(event) => setClaimNumber(event.target.value)}
                        placeholder={t('wrapUp.claimNumber.placeholder')}
                        disabled={claimAlreadyOpen}
                      />
                    </label>
                  </div>
                </>
              ) : null}
            </section>
          ) : null}

          {summary === 'CallbackAgreed' ? (
            <section>
              <p className="cc-rail-label">{t('wrapUp.callback.label')}</p>
              <label className="cc-field">
                <span>{t('wrapUp.callback.datetime')}</span>
                <input
                  className="cc-input-mono"
                  type="datetime-local"
                  value={callbackLocal}
                  onChange={(event) => setCallbackLocal(event.target.value)}
                  required
                />
              </label>
              <p className="cc-muted cc-small-text">{t('wrapUp.callback.hint')}</p>
              <label className="cc-field">
                <span>{t('wrapUp.callbackNote.label')}</span>
                <textarea
                  value={callbackNote}
                  onChange={(event) => setCallbackNote(event.target.value)}
                  placeholder={t('wrapUp.callbackNote.placeholder')}
                  rows={2}
                  maxLength={MAX_NOTE_LENGTH}
                />
              </label>
            </section>
          ) : null}

          {summary === 'NotReached' ? (
            <section>
              <p className="cc-rail-label">{t('wrapUp.notReached.label')}</p>
              <label className="cc-field">
                <span>{t('wrapUp.notReached.question')}</span>
                <select
                  value={reason}
                  onChange={(event) => setReason(event.target.value as WrapUpReason)}
                >
                  {REASONS.map((option) => (
                    <option key={option.id} value={option.id}>
                      {t(option.labelKey)}
                    </option>
                  ))}
                </select>
              </label>
              <label className="cc-field">
                <span>{t('wrapUp.notReached.callback')}</span>
                <input
                  className="cc-input-mono"
                  type="datetime-local"
                  value={callbackLocal}
                  onChange={(event) => setCallbackLocal(event.target.value)}
                />
              </label>
              <p className="cc-muted cc-small-text">{t('wrapUp.notReached.hint')}</p>
              <label className="cc-field">
                <span>{t('wrapUp.callbackNote.label')}</span>
                <textarea
                  value={callbackNote}
                  onChange={(event) => setCallbackNote(event.target.value)}
                  placeholder={t('wrapUp.callbackNote.placeholder')}
                  rows={2}
                  maxLength={MAX_NOTE_LENGTH}
                />
              </label>
            </section>
          ) : null}

          <label className="cc-field">
            <span>{t('wrapUp.notes.label')}</span>
            <textarea
              value={note}
              onChange={(event) => setNote(event.target.value)}
              placeholder={t('wrapUp.notes.placeholder')}
              rows={3}
              maxLength={MAX_NOTE_LENGTH}
            />
          </label>

          <section className="cc-wrapup-actions">
            <strong>{t('wrapUp.automaticActions.title')}</strong>
            <ul>
              {actions.map((action) => (
                <li key={action}>{action}</li>
              ))}
            </ul>
          </section>

          {error ? <div className="cc-alert">{error}</div> : null}
        </div>

        <footer className="cc-wrapup-foot">
          <button type="button" className="cc-secondary" onClick={onClose} disabled={saving}>
            {t('common.cancel')}
          </button>
          <button type="submit" className="cc-primary" disabled={!canSave}>
            {saving ? t('common.saving') : t('wrapUp.save')}
          </button>
        </footer>
      </form>
    </div>,
    document.body,
  );
}
