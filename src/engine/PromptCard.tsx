import { type FormEvent, useState } from 'react';
import { useEngineStore } from './store';

/**
 * Popup for a question sent by the PBX (POST /api/prompts). The HTTP request
 * on the PBX side stays open until the operator picks an option here.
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

  const caller = typeof prompt.meta?.caller === 'string' ? prompt.meta.caller : null;

  function submitCustom(event: FormEvent) {
    event.preventDefault();
    if (custom.trim()) {
      answerPrompt(custom.trim());
    }
  }

  return (
    <aside className="cc-prompt" role="dialog" aria-live="assertive" aria-label={prompt.title}>
      <div className="cc-prompt-head">
        <span>Richiesta dal centralino</span>
        <span className="cc-badge cc-badge-info">In attesa</span>
      </div>

      <strong className="cc-prompt-title">{prompt.title}</strong>
      <p className="cc-prompt-question">{prompt.question}</p>
      {caller ? <p className="cc-muted">Chiamante: {caller}</p> : null}

      {error ? <div className="cc-alert">{error}</div> : null}

      {prompt.options.length > 0 ? (
        <div className="cc-prompt-options">
          {prompt.options.map((option) => (
            <button
              key={option.value}
              type="button"
              className="cc-primary cc-small"
              disabled={busy}
              onClick={() => answerPrompt(option.value)}
            >
              {option.label}
            </button>
          ))}
        </div>
      ) : null}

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
        La chiamata resta in attesa finché non rispondi. Non chiudere questa finestra.
      </p>
    </aside>
  );
}
