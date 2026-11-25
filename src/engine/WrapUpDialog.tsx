import { type FormEvent, useEffect, useState } from 'react';
import { errorMessage, wrapUpCase } from './api';
import type { WrapUpOutcome, WrapUpPayload, WrapUpReason, WrapUpSummary } from './api';
import type { CaseItem } from './types';

const SUMMARIES: Array<{ id: WrapUpSummary; title: string; hint: string }> = [
  {
    id: 'DecisionTaken',
    title: 'Decisione presa',
    hint: 'Cliente raggiunto, la pratica può chiudersi qui',
  },
  {
    id: 'CallbackAgreed',
    title: 'Ricontatto concordato',
    hint: 'Il cliente vuole essere richiamato',
  },
  {
    id: 'NotReached',
    title: 'Non raggiunto',
    hint: 'Nessuna risposta, occupato o numero errato',
  },
];

const REASONS: Array<{ id: WrapUpReason; label: string }> = [
  { id: 'NoAnswer', label: 'Nessuna risposta' },
  { id: 'Busy', label: 'Occupato' },
  { id: 'WrongNumber', label: 'Numero errato' },
];

const OUTCOMES: Array<{ id: WrapUpOutcome; title: string; hint: string }> = [
  {
    id: 'Channeled',
    title: 'Canalizzato',
    hint: 'La pratica prosegue con la carrozzeria / MyCarSafe',
  },
  {
    id: 'NotChanneled',
    title: 'Non canalizzato',
    hint: 'Il cliente ha rifiutato la carrozzeria',
  },
  {
    id: 'NotChannelable',
    title: 'Non canalizzabile',
    hint: 'Tipo sinistro non idoneo',
  },
];

const SUBSTATES: Record<'NotChanneled' | 'NotChannelable', string[]> = {
  NotChanneled: [
    'Cliente ha rifiutato',
    'Prezzo non competitivo',
    'Ha già una carrozzeria',
    'Altro',
  ],
  NotChannelable: [
    'Tipo sinistro non idoneo',
    'Veicolo non assicurato',
    'Fuori zona',
    'Altro',
  ],
};

type Props = {
  caseItem: CaseItem;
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

export function WrapUpDialog({ caseItem, onClose, onSaved }: Props) {
  const [summary, setSummary] = useState<WrapUpSummary>('DecisionTaken');
  const [outcome, setOutcome] = useState<WrapUpOutcome>('Channeled');
  const [substate, setSubstate] = useState('');
  const [reason, setReason] = useState<WrapUpReason>('NoAnswer');
  const [note, setNote] = useState('');
  const [callbackLocal, setCallbackLocal] = useState('');
  const [appointmentLocal, setAppointmentLocal] = useState('');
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

  const substateRequired =
    summary === 'DecisionTaken' && outcome !== 'Channeled' && !substate.trim();
  const callbackRequired = summary === 'CallbackAgreed' && !callbackLocal;
  const canSave = !saving && !substateRequired && !callbackRequired;

  const actions: string[] = [];
  if (summary === 'DecisionTaken') {
    if (outcome === 'Channeled') {
      actions.push('Imposta lo stato Canalizzato.');
      actions.push(
        claimNumber.trim()
          ? 'Apre il sinistro con il numero indicato e passa a Sinistro aperto.'
          : 'Resta In attesa sinistro finché non viene inserito il numero.',
      );
      actions.push('Email e SMS a cliente e carrozzeria: simulati in questa PoC.');
    } else {
      actions.push('Chiude la pratica con esito definitivo.');
      actions.push('Nessuna email di apertura sinistro.');
    }
  } else if (summary === 'CallbackAgreed') {
    actions.push("La pratica torna in testa alla coda all'orario concordato.");
    actions.push('Promemoria prima del ricontatto e SMS al cliente: simulati.');
  } else {
    actions.push('Conta un tentativo in più sulla pratica.');
    actions.push('Porta la pratica in Da richiamare e invia l’SMS di tentato contatto (simulato).');
    if (caseItem.attemptCount + 1 >= caseItem.maxAttempts) {
      actions.push('Ultimo tentativo: la pratica diventa Non canalizzato.');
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
      appointmentAtUtc:
        summary === 'DecisionTaken' && outcome === 'Channeled' && appointmentLocal
          ? new Date(appointmentLocal).toISOString()
          : null,
      claimNumber:
        summary === 'DecisionTaken' && outcome === 'Channeled' && !claimAlreadyOpen
          ? claimNumber.trim() || null
          : null,
    };

    setSaving(true);
    setError(null);
    try {
      const updated = await wrapUpCase(caseItem.id, payload);
      onSaved(updated);
    } catch (saveError) {
      setError(errorMessage(saveError));
    } finally {
      setSaving(false);
    }
  }

  return (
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
          <p className="cc-prompt-head">Chiudi chiamata</p>
          <h2 id="wrapup-title">
            {caseItem.lastName} {caseItem.firstName} · {caseItem.externalRef ?? `#${caseItem.id}`}
          </h2>
        </header>

        <div className="cc-wrapup-body">
          <section>
            <p className="cc-rail-label">Riepilogo chiamata · uno per ogni chiamata</p>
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
                    <strong>{option.title}</strong>
                    <span>{option.hint}</span>
                  </span>
                </label>
              ))}
            </div>
          </section>

          {summary === 'DecisionTaken' ? (
            <section>
              <p className="cc-rail-label">Esito pratica · uno per pratica, definitivo</p>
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
                        {option.title}
                        {option.id === 'Channeled'
                          ? claimAlreadyOpen
                            ? ' · Sinistro aperto'
                            : ' · In attesa sinistro'
                          : ''}
                      </strong>
                      <span>{option.hint}</span>
                    </span>
                  </label>
                ))}
              </div>

              {outcome !== 'Channeled' ? (
                <label className="cc-field">
                  <span>Sottostato (obbligatorio)</span>
                  <select
                    value={substate}
                    onChange={(event) => setSubstate(event.target.value)}
                  >
                    <option value="">Scegli un sottostato…</option>
                    {SUBSTATES[outcome].map((value) => (
                      <option key={value} value={value}>
                        {value}
                      </option>
                    ))}
                  </select>
                </label>
              ) : null}

              {outcome === 'Channeled' ? (
                <div className="cc-wrapup-grid">
                  <label className="cc-field">
                    <span>Data appuntamento (facoltativa)</span>
                    <input
                      type="datetime-local"
                      value={appointmentLocal}
                      onChange={(event) => setAppointmentLocal(event.target.value)}
                    />
                  </label>
                  <label className="cc-field">
                    <span>Numero sinistro {claimAlreadyOpen ? '(già aperto)' : '(facoltativo)'}</span>
                    <input
                      value={claimAlreadyOpen ? (caseItem.claimNumber ?? '') : claimNumber}
                      onChange={(event) => setClaimNumber(event.target.value)}
                      placeholder="SN-000123"
                      disabled={claimAlreadyOpen}
                    />
                  </label>
                </div>
              ) : null}
            </section>
          ) : null}

          {summary === 'CallbackAgreed' ? (
            <section>
              <p className="cc-rail-label">Ricontatto concordato</p>
              <label className="cc-field">
                <span>Data e ora (obbligatorie)</span>
                <input
                  type="datetime-local"
                  value={callbackLocal}
                  onChange={(event) => setCallbackLocal(event.target.value)}
                  required
                />
              </label>
              <p className="cc-muted cc-small-text">
                L’orario è promesso al cliente e porta la pratica in testa a tutta la coda.
              </p>
            </section>
          ) : null}

          {summary === 'NotReached' ? (
            <section>
              <p className="cc-rail-label">Motivo (obbligatorio)</p>
              <label className="cc-field">
                <span>Perché non è stato raggiunto</span>
                <select
                  value={reason}
                  onChange={(event) => setReason(event.target.value as WrapUpReason)}
                >
                  {REASONS.map((option) => (
                    <option key={option.id} value={option.id}>
                      {option.label}
                    </option>
                  ))}
                </select>
              </label>
              <label className="cc-field">
                <span>Mio ricontatto (facoltativo)</span>
                <input
                  type="datetime-local"
                  value={callbackLocal}
                  onChange={(event) => setCallbackLocal(event.target.value)}
                />
              </label>
              <p className="cc-muted cc-small-text">
                È un promemoria personale: non viene promesso al cliente.
              </p>
            </section>
          ) : null}

          <label className="cc-field">
            <span>Note</span>
            <textarea
              value={note}
              onChange={(event) => setNote(event.target.value)}
              placeholder="Scrivi cosa è successo in questa chiamata…"
              rows={3}
              maxLength={2000}
            />
          </label>

          <section className="cc-wrapup-actions">
            <strong>Azioni automatiche dopo il salvataggio</strong>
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
            Annulla
          </button>
          <button type="submit" className="cc-primary" disabled={!canSave}>
            {saving ? 'Salvataggio…' : 'Salva esito'}
          </button>
        </footer>
      </form>
    </div>
  );
}
