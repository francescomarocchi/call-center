import { type FormEvent, useState } from 'react';
import { STATUS_LABELS } from './labels';
import { navigate } from './routing';
import { useEngineStore } from './store';

type PromptCase = {
  id: number;
  externalRef: string | null;
  firstName: string;
  lastName: string;
  taxCode: string | null;
  status: string;
  assignedOperatorId: number | null;
  assignedOperatorName: string | null;
};

function readCases(meta: Record<string, unknown> | null | undefined): PromptCase[] {
  const raw = meta?.cases;
  if (!Array.isArray(raw)) {
    return [];
  }

  return raw
    .filter((item): item is Record<string, unknown> => typeof item === 'object' && item !== null)
    .filter((item) => typeof item.id === 'number')
    .map((item) => ({
      id: item.id as number,
      externalRef: typeof item.externalRef === 'string' ? item.externalRef : null,
      firstName: typeof item.firstName === 'string' ? item.firstName : '',
      lastName: typeof item.lastName === 'string' ? item.lastName : '',
      taxCode: typeof item.taxCode === 'string' ? item.taxCode : null,
      status: typeof item.status === 'string' ? item.status : '',
      assignedOperatorId:
        typeof item.assignedOperatorId === 'number' ? item.assignedOperatorId : null,
      assignedOperatorName:
        typeof item.assignedOperatorName === 'string' ? item.assignedOperatorName : null,
    }));
}

/**
 * Blocking decision modal for a PBX prompt. Incoming calls must be handled
 * before the operator continues: choose a case and receive the call, receive
 * it without a case, or decline it.
 */
export function PromptCard() {
  const prompt = useEngineStore((s) => s.prompt);
  const busy = useEngineStore((s) => s.promptBusy);
  const error = useEngineStore((s) => s.promptError);
  const answerPrompt = useEngineStore((s) => s.answerPrompt);
  const [custom, setCustom] = useState('');

  if (!prompt) {
    return null;
  }

  const meta = prompt.meta ?? null;
  const caller = typeof meta?.caller === 'string' ? meta.caller : null;
  const extension =
    typeof meta?.extension === 'string'
      ? meta.extension
      : (prompt.options.find((option) => option.value !== '__decline__')?.value ?? '');
  const cases = readCases(meta);
  const selectingCase = meta?.purpose === 'select-case';

  function receiveWithCase(item: PromptCase) {
    if (!extension) {
      return;
    }
    const sent = answerPrompt(extension, item.id);
    if (sent) {
      navigate({ name: 'case', id: item.id });
    }
  }

  function receiveWithoutCase() {
    if (extension) {
      answerPrompt(extension, null);
    }
  }

  function submitCustom(event: FormEvent) {
    event.preventDefault();
    if (custom.trim()) {
      answerPrompt(custom.trim(), null);
    }
  }

  return (
    <div className="cc-prompt-backdrop">
      <section
        className="cc-prompt"
        role="dialog"
        aria-modal="true"
        aria-live="assertive"
        aria-label={prompt.title}
      >
        <div className="cc-prompt-head">
          <span>{selectingCase ? 'Chiamata in arrivo' : 'Chiamata in ingresso'}</span>
          <span className="cc-badge cc-badge-info">
            {selectingCase ? 'In squillo' : 'In attesa'}
          </span>
        </div>

        <strong className="cc-prompt-title">{prompt.title}</strong>
        <p className="cc-prompt-question">{prompt.question}</p>
        {caller ? <p className="cc-muted">Chiamante: {caller}</p> : null}

        {error ? <div className="cc-alert">{error}</div> : null}

        {cases.length > 0 ? (
          <div className="cc-prompt-cases">
            {cases.map((item) => (
              <button
                key={item.id}
                type="button"
                className="cc-prompt-case"
                disabled={busy || !extension}
                onClick={() => receiveWithCase(item)}
              >
                <span className="cc-prompt-case-main">
                  <strong>{item.externalRef ?? `#${item.id}`}</strong>
                  <span>
                    {item.lastName} {item.firstName}
                  </span>
                  <small className="cc-muted">
                    {STATUS_LABELS[item.status] ?? item.status}
                    {item.assignedOperatorName
                      ? ` · ${item.assignedOperatorName}`
                      : ' · Non assegnata'}
                  </small>
                </span>
                <span className="cc-prompt-case-action">
                  {selectingCase ? 'Seleziona questa pratica' : 'Ricevi con questa pratica'}
                </span>
              </button>
            ))}
          </div>
        ) : (
          <p className="cc-muted">Nessuna pratica aperta per questo numero.</p>
        )}

        <div className="cc-prompt-actions">
          <button
            type="button"
            className="cc-primary"
            disabled={busy || !extension}
            onClick={receiveWithoutCase}
          >
            {selectingCase ? 'Nessuna pratica' : 'Ricevi senza pratica'}
          </button>
          <button
            type="button"
            className="cc-secondary"
            disabled={busy}
            onClick={() => answerPrompt('__decline__', null)}
          >
            {selectingCase ? 'Chiudi' : 'Rifiuta'}
          </button>
        </div>

        {prompt.allowCustom ? (
          <form className="cc-prompt-custom" onSubmit={submitCustom}>
            <input
              value={custom}
              onChange={(event) => setCustom(event.target.value)}
              placeholder="Risposta libera…"
              autoFocus
            />
            <button type="submit" className="cc-secondary cc-small" disabled={busy || !custom.trim()}>
              Invia
            </button>
          </form>
        ) : null}

        <p className="cc-muted cc-prompt-hint">
          {selectingCase
            ? 'La chiamata sta squillando sul tuo interno. Seleziona la pratica per collegarla; puoi anche chiudere e collegarla più tardi.'
            : 'La chiamata resta in attesa finché non scegli. Se ricevi, rispondi sul telefono o sull’app 3CX. Se rifiuti, va al fallback della coda.'}
        </p>
      </section>
    </div>
  );
}
