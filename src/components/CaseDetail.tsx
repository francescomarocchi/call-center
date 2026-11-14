import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { demoCallHistory } from '../workspace/data';
import {
  formatDuration,
  formatMoney,
  formatPhone,
  formatShortDate,
  formatTime,
  isDue,
  STATUS_LABEL,
} from '../workspace/format';
import { fetchCallHistory } from '../workspace/history';
import {
  AlertIcon,
  ArrowInIcon,
  ArrowOutIcon,
  CalendarIcon,
  CarIcon,
  CheckIcon,
  ClockIcon,
  MailIcon,
  PhoneIcon,
  PhoneOffIcon,
  PinIcon,
  RefreshIcon,
  ShieldIcon,
  SparkIcon,
} from '../workspace/icons';
import type {
  AgendaCase,
  AgendaStatus,
  CallHistoryResponse,
} from '../workspace/types';
import { useOperatorCall } from '../workspace/useOperatorCall';

const OUTCOME_OPTIONS = [
  'Interessato · da richiamare',
  'Appuntamento fissato',
  'Da richiamare',
  'Non risposto',
  'Non interessato',
] as const;

function statusForOutcome(
  value: string,
  fallback: AgendaStatus,
): AgendaStatus {
  switch (value) {
    case 'Interessato · da richiamare':
      return 'contacted';
    case 'Appuntamento fissato':
      return 'appointment';
    case 'Da richiamare':
      return 'callback';
    case 'Non risposto':
      return 'todo';
    case 'Non interessato':
      return 'not-interested';
    default:
      return fallback;
  }
}

export default function CaseDetail({
  item,
  operatorExtension,
  onChange,
}: {
  item: AgendaCase;
  operatorExtension: string;
  onChange: (next: AgendaCase) => void;
}) {
  const [refreshKey, setRefreshKey] = useState(0);
  const [history, setHistory] = useState<CallHistoryResponse | null>(null);
  const [historyLoading, setHistoryLoading] = useState(true);
  const [historyError, setHistoryError] = useState<string | null>(null);

  const [outcome, setOutcome] = useState(item.outcome);
  const [notes, setNotes] = useState(item.notes);
  const [saved, setSaved] = useState(false);
  const historyRetry = useRef<ReturnType<typeof setTimeout> | null>(null);
  const forceRefresh = useRef(false);

  const handleCallEnded = useCallback(() => {
    // 3CX may need a few seconds to write the CDR/history row.
    setRefreshKey((value) => value + 1);
    if (historyRetry.current) clearTimeout(historyRetry.current);
    historyRetry.current = setTimeout(
      () => setRefreshKey((value) => value + 1),
      4_000,
    );
  }, []);

  useEffect(
    () => () => {
      if (historyRetry.current) clearTimeout(historyRetry.current);
    },
    [],
  );

  const call = useOperatorCall(handleCallEnded);

  const loadHistory = useCallback(
    async (signal: AbortSignal, force = false) => {
      setHistoryLoading(true);
      setHistoryError(null);

      try {
        const result = await fetchCallHistory(
          item.customer.phone,
          signal,
          force,
        );
        if (signal.aborted) return;
        setHistory(result);
      } catch (error) {
        if (signal.aborted) return;
        const message =
          error instanceof Error
            ? error.message
            : 'Storico chiamate non disponibile.';
        setHistoryError(message);
        setHistory({
          source: 'unavailable',
          phone: item.customer.phone,
          calls: [],
          warning: message,
        });
      } finally {
        if (!signal.aborted) setHistoryLoading(false);
      }
    },
    [item.customer.phone],
  );

  useEffect(() => {
    const controller = new AbortController();
    const force = forceRefresh.current;
    forceRefresh.current = false;
    void loadHistory(controller.signal, force);
    return () => controller.abort();
  }, [loadHistory, refreshKey]);

  useEffect(() => {
    if (!saved) return;
    const timer = setTimeout(() => setSaved(false), 2_500);
    return () => clearTimeout(timer);
  }, [saved]);

  const callPhase = call.placing ? 'placing' : (call.callState?.phase ?? 'idle');
  const callInProgress =
    callPhase === 'placing' ||
    callPhase === 'ringing' ||
    callPhase === 'dialing' ||
    callPhase === 'active';

  const live3cx = Boolean(
    history?.source === '3cx' && history.calls.length > 0,
  );
  const report = Boolean(
    history?.source === '3cx-report' && history.calls.length > 0,
  );
  const journal = Boolean(
    history?.source === 'journal' && history.calls.length > 0,
  );
  const hasRealCalls = live3cx || report || journal;
  const calls = hasRealCalls ? history!.calls : demoCallHistory(item);
  const sourceKind = live3cx
    ? 'live'
    : report
      ? 'report'
      : journal
        ? 'journal'
        : 'demo';
  const sourceNote = historyLoading
    ? null
    : live3cx || report
      ? null
      : journal
        ? (history?.warning ?? 'Storico XAPI non disponibile.')
        : history?.source === '3cx' && history.calls.length === 0
          ? '3CX non ha ancora registrato chiamate per questo numero.'
          : (historyError ?? history?.warning ?? null);

  const initial = item.customer.name
    .split(' ')
    .map((part) => part[0])
    .slice(0, 2)
    .join('');

  const handleSave = () => {
    onChange({
      ...item,
      outcome: outcome.trim(),
      notes: notes.trim(),
      status: statusForOutcome(outcome.trim(), item.status),
    });
    setSaved(true);
  };

  return (
    <article className="cd">
      <header className="cd-head">
        <div className="cd-head-top">
          <span className="cd-eyebrow">Agenda / {item.id}</span>
          <div className="cd-head-tags">
            {item.priority === 'alta' && (
              <span className="cd-priority">Priorità alta</span>
            )}
            <span className={`cc-status cc-status--${item.status}`}>
              {STATUS_LABEL[item.status]}
            </span>
            <span className={`cd-slot-chip ${isDue(item.scheduledAt) && item.status === 'todo' ? 'is-due' : ''}`}>
              <ClockIcon />
              {formatTime(item.scheduledAt)} · {item.durationMinutes} min
            </span>
          </div>
        </div>

        <div className="cd-hero">
          <div className="cd-hero-identity">
            <span className="cd-hero-avatar">{initial}</span>
            <div>
              <h1>{item.customer.name}</h1>
              <p>
                {item.vehicle.make} {item.vehicle.model}
                <i>·</i>
                {item.vehicle.plate}
                <i>·</i>
                {item.vehicle.year}
              </p>
            </div>
          </div>

          <button
            type="button"
            className="cd-call-button"
            onClick={() => void call.start(item.customer.phone)}
            disabled={callInProgress}
          >
            {callInProgress ? (
              <>
                <span className="cd-spinner" aria-hidden="true" />
                Chiamata in corso
              </>
            ) : (
              <>
                <PhoneIcon />
                Chiama cliente
              </>
            )}
          </button>
        </div>

        <div className="cd-contact-line">
          <span>
            <PhoneIcon />
            {formatPhone(item.customer.phone)}
          </span>
          <span>
            <MailIcon />
            {item.customer.email}
          </span>
          <span>
            <PinIcon />
            {item.customer.address}
          </span>
        </div>

        {call.error && (
          <p className="cd-alert" role="alert">
            <AlertIcon />
            {call.error}
          </p>
        )}

        {callPhase !== 'idle' && (
          <div className={`cd-callstate cd-callstate--${callPhase}`} role="status">
            <span className="cd-callstate-pulse" aria-hidden="true" />
            <div className="cd-callstate-text">
              <strong>{callPhaseLabel(callPhase)}</strong>
              <span>
                {callPhaseDetail(
                  callPhase,
                  call.destination ?? item.customer.phone,
                  operatorExtension,
                )}
              </span>
            </div>

            {callInProgress && call.callState && (
              <button
                type="button"
                className="cd-hangup"
                onClick={() => void call.hangup()}
                disabled={call.hangupPending}
              >
                <PhoneOffIcon />
                {call.hangupPending ? 'Chiusura…' : 'Riaggancia'}
              </button>
            )}

            {callPhase === 'ended' && (
              <button
                type="button"
                className="cd-secondary"
                onClick={() => call.reset()}
              >
                Nuova chiamata
              </button>
            )}
          </div>
        )}
      </header>

      <div className="cd-grid">
        <section className="cd-card">
          <CardHead icon={<PhoneIcon />} title="Cliente" />
          <dl className="cd-facts">
            <Fact label="Nome" value={item.customer.name} />
            <Fact label="Telefono" value={formatPhone(item.customer.phone)} />
            <Fact label="Email" value={item.customer.email} />
            <Fact label="Indirizzo" value={item.customer.address} />
            <Fact label="Lingua" value={item.customer.language} />
          </dl>
        </section>

        <section className="cd-card">
          <CardHead icon={<CarIcon />} title="Veicolo" />
          <div className="cd-plate">{item.vehicle.plate}</div>
          <dl className="cd-facts">
            <Fact
              label="Modello"
              value={`${item.vehicle.make} ${item.vehicle.model}`}
            />
            <Fact label="Anno" value={String(item.vehicle.year)} />
            <Fact label="Colore" value={item.vehicle.color} />
          </dl>
        </section>

        <section className="cd-card cd-card--wide">
          <CardHead icon={<ShieldIcon />} title="Pratica e sinistro" />
          <div className="cd-claim-grid">
            <Fact label="Compagnia" value={item.claim.insurer} />
            <Fact label="Numero sinistro" value={item.claim.claimNumber} />
            <Fact label="Polizza" value={item.claim.policy} />
            <Fact label="Denunciato il" value={item.claim.reportedAt} />
            <Fact
              label="Importo stimato"
              value={formatMoney(item.claim.estimate)}
            />
            <Fact
              label="Franchigia cliente"
              value={formatMoney(item.claim.deductible)}
            />
          </div>
          <p className="cd-damage">
            <span>Danno dichiarato</span>
            {item.claim.damage}
          </p>
        </section>

        <section className="cd-card cd-card--pitch cd-card--wide">
          <CardHead icon={<SparkIcon />} title="La proposta Car Body Center" />
          <div className="cd-shop">
            <div>
              <h3>{item.bodyShop.name}</h3>
              <p>
                {item.bodyShop.address} · {item.bodyShop.distanceKm} km
              </p>
            </div>
            <span className="cd-slot-available">
              <CalendarIcon />
              Primo slot: {item.bodyShop.nextSlot}
            </span>
          </div>

          <ul className="cd-benefits">
            {item.bodyShop.benefits.map((benefit) => (
              <li key={benefit}>
                <CheckIcon />
                {benefit}
              </li>
            ))}
          </ul>

          <p className="cd-pitch-note">
            Il cliente non anticipa nulla oltre alla franchigia: la riparazione
            viene fatturata direttamente all’assicurazione e seguita
            dall’officina.
          </p>
        </section>

        <section className="cd-card cd-card--wide">
          <CardHead icon={<PhoneIcon />} title="Scaletta della chiamata" />
          <ol className="cd-script">
            {item.script.map((step) => (
              <li key={step}>{step}</li>
            ))}
          </ol>
        </section>

        <section className="cd-card cd-card--wide">
          <CardHead
            icon={<CheckIcon />}
            title="Esito e note"
            action={
              saved ? (
                <span className="cd-saved">
                  <CheckIcon />
                  Esito salvato
                </span>
              ) : undefined
            }
          />

          <div className="cd-outcome">
            <label>
              <span>Esito della chiamata</span>
              <select
                value={outcome}
                onChange={(event) => {
                  setOutcome(event.currentTarget.value);
                  setSaved(false);
                }}
              >
                <option value="">Seleziona un esito…</option>
                {item.outcome &&
                  !OUTCOME_OPTIONS.includes(
                    item.outcome as (typeof OUTCOME_OPTIONS)[number],
                  ) && <option value={item.outcome}>{item.outcome}</option>}
                {OUTCOME_OPTIONS.map((option) => (
                  <option key={option} value={option}>
                    {option}
                  </option>
                ))}
              </select>
            </label>

            <label>
              <span>Note per il prossimo contatto</span>
              <textarea
                value={notes}
                rows={4}
                onChange={(event) => {
                  setNotes(event.currentTarget.value);
                  setSaved(false);
                }}
                placeholder="Annota disponibilità, obiezioni, accordi…"
              />
            </label>

            <div className="cd-outcome-actions">
              <button
                type="button"
                className="cd-save"
                onClick={handleSave}
                disabled={
                  outcome.trim() === item.outcome.trim() &&
                  notes.trim() === item.notes.trim()
                }
              >
                <CheckIcon />
                Salva esito
              </button>
              <span className="cd-hint">
                L’esito aggiorna lo stato della voce in agenda.
              </span>
            </div>
          </div>
        </section>

        <section className="cd-card cd-card--wide">
          <CardHead
            icon={<ClockIcon />}
            title="Storico chiamate"
            subtitle="Chiamate associate al numero del cliente"
            action={
              <div className="cd-history-actions">
                <span className={`cd-source is-${sourceKind}`}>
                  {sourceKind === 'live'
                    ? '3CX · CallHistoryView'
                    : sourceKind === 'report'
                      ? '3CX · CDR report'
                      : sourceKind === 'journal'
                        ? '3CX · Call Control'
                        : 'Demo'}
                </span>
                <button
                  type="button"
                  className="cd-refresh"
                  onClick={() => {
                    forceRefresh.current = true;
                    setRefreshKey((value) => value + 1);
                  }}
                  disabled={historyLoading}
                  title="Forza un nuovo tentativo su 3CX"
                >
                  <RefreshIcon className={historyLoading ? 'is-spinning' : ''} />
                </button>
              </div>
            }
          />

          {sourceNote && (
            <p className={`cd-source-note is-${sourceKind}`} role="status">
              <AlertIcon />
              {sourceKind === 'journal' ? (
                <>
                  Le chiamate reali fatte da questa postazione sono registrate
                  via 3CX Call Control. {sourceNote}
                </>
              ) : (
                `${sourceNote} Storico demo mostrato per questa PoC.`
              )}
            </p>
          )}

          {historyLoading && !history ? (
            <div className="cd-history-skeleton" aria-hidden="true">
              <i />
              <i />
              <i />
            </div>
          ) : (
            <div className="cd-history">
              {calls.map((entry) => (
                <div key={entry.id} className="cd-history-row">
                  <span
                    className={
                      entry.answered
                        ? `cd-history-direction is-${entry.direction}`
                        : `cd-history-direction is-${entry.direction} is-missed`
                    }
                    title={
                      entry.direction === 'inbound'
                        ? 'Chiamata in ingresso'
                        : 'Chiamata in uscita'
                    }
                  >
                    {entry.direction === 'inbound' ? (
                      <ArrowInIcon />
                    ) : (
                      <ArrowOutIcon />
                    )}
                  </span>

                  <div className="cd-history-main">
                    <div>
                      <strong>
                        {entry.direction === 'inbound'
                          ? 'In ingresso'
                          : 'In uscita'}
                      </strong>
                      <span
                        className={
                          entry.answered
                            ? 'cd-history-outcome'
                            : 'cd-history-outcome is-missed'
                        }
                      >
                        {entry.outcome}
                      </span>
                    </div>
                    <span>
                      {formatShortDate(entry.startedAt)} ·{' '}
                      {formatTime(entry.startedAt)}
                      {entry.operator ? ` · ${entry.operator}` : ''}
                      {entry.extension ? ` · int. ${entry.extension}` : ''}
                    </span>
                  </div>

                  <span className="cd-history-duration">
                    {formatDuration(entry.durationSeconds)}
                  </span>

                  {entry.recordingId && (
                    <span className="cd-recording" title="Registrazione disponibile su 3CX">
                      Recording
                    </span>
                  )}
                </div>
              ))}
            </div>
          )}
        </section>
      </div>
    </article>
  );
}

function CardHead({
  icon,
  title,
  subtitle,
  action,
}: {
  icon: ReactNode;
  title: string;
  subtitle?: string;
  action?: ReactNode;
}) {
  return (
    <div className="cd-card-head">
      <span className="cd-card-icon">{icon}</span>
      <div className="cd-card-title">
        <h2>{title}</h2>
        {subtitle && <p>{subtitle}</p>}
      </div>
      {action && <div className="cd-card-action">{action}</div>}
    </div>
  );
}

function Fact({ label, value }: { label: string; value: string }) {
  return (
    <div className="cd-fact">
      <dt>{label}</dt>
      <dd>{value}</dd>
    </div>
  );
}

function callPhaseLabel(phase: string): string {
  switch (phase) {
    case 'placing':
      return 'Avvio chiamata…';
    case 'ringing':
      return 'Rispondi sull’interno';
    case 'dialing':
      return 'Sto chiamando il cliente';
    case 'active':
      return 'Chiamata attiva';
    case 'ended':
      return 'Chiamata terminata';
    default:
      return 'Chiamata';
  }
}

function callPhaseDetail(
  phase: string,
  destination: string,
  extension: string,
): string {
  const phone = formatPhone(destination);
  switch (phase) {
    case 'placing':
      return 'Invio del comando a 3CX…';
    case 'ringing':
      return `3CX sta chiamando l’interno ${extension}. Rispondi per collegare ${phone}.`;
    case 'dialing':
      return `In attesa che ${phone} risponda.`;
    case 'active':
      return `Conversazione in corso con ${phone}.`;
    case 'ended':
      return 'Registra l’esito e aggiorna la pratica.';
    default:
      return '';
  }
}
