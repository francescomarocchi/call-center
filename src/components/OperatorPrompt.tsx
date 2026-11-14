import { useEffect, useRef, useState } from 'react';
import type { OperatorPrompt } from '../api';
import { useOperatorPrompt } from '../workspace/useOperatorPrompt';
import '../workspace/prompts.css';

/**
 * Rendered once in the workspace. Shows the oldest externally triggered prompt
 * as a modal dialog; further prompts stay queued and appear after it closes.
 */
export default function OperatorPromptHost() {
  const { prompt, pending, submitting, error, answer } = useOperatorPrompt();

  if (!prompt) return null;

  return (
    <PromptDialog
      key={prompt.requestId}
      prompt={prompt}
      pending={pending}
      submitting={submitting}
      error={error}
      onAnswer={answer}
    />
  );
}

function PromptDialog({
  prompt,
  pending,
  submitting,
  error,
  onAnswer,
}: {
  prompt: OperatorPrompt;
  pending: number;
  submitting: boolean;
  error: string | null;
  onAnswer: (value: string) => Promise<void>;
}) {
  const [custom, setCustom] = useState('');
  const firstOption = useRef<HTMLButtonElement>(null);
  const secondsLeft = useCountdown(prompt.expiresAt);

  useEffect(() => {
    firstOption.current?.focus();
  }, []);

  const submitCustom = () => {
    const value = custom.trim();
    if (value) void onAnswer(value);
  };

  return (
    <div className="cc-prompt-backdrop" role="presentation">
      <section
        className="cc-prompt"
        role="dialog"
        aria-modal="true"
        aria-labelledby="cc-prompt-title"
        aria-describedby="cc-prompt-question"
      >
        <header className="cc-prompt-head">
          <span className="cc-prompt-pulse" aria-hidden="true" />
          <div>
            <p className="cc-prompt-eyebrow">Richiesta dal centralino</p>
            <h2 id="cc-prompt-title">{prompt.title}</h2>
          </div>
        </header>

        <p id="cc-prompt-question" className="cc-prompt-question">
          {prompt.question}
        </p>

        {prompt.options.length > 0 && (
          <div
            className="cc-prompt-options"
            role="group"
            aria-label="Scegli una risposta"
          >
            {prompt.options.map((option, index) => (
              <button
                key={option.value}
                ref={index === 0 ? firstOption : undefined}
                type="button"
                className="cc-prompt-option"
                disabled={submitting}
                onClick={() => void onAnswer(option.value)}
              >
                <strong>{option.label}</strong>
                {option.label !== option.value && <span>{option.value}</span>}
              </button>
            ))}
          </div>
        )}

        {prompt.allowCustom && (
          <div className="cc-prompt-custom">
            <input
              type="text"
              value={custom}
              onChange={(event) => setCustom(event.currentTarget.value)}
              onKeyDown={(event) => {
                if (event.key === 'Enter') {
                  event.preventDefault();
                  submitCustom();
                }
              }}
              placeholder="Scrivi una risposta"
              aria-label="Risposta personalizzata"
              disabled={submitting}
            />
            <button
              type="button"
              disabled={submitting || !custom.trim()}
              onClick={submitCustom}
            >
              Invia
            </button>
          </div>
        )}

        {error && (
          <p className="cc-prompt-error" role="alert">
            {error}
          </p>
        )}

        <footer className="cc-prompt-foot">
          <span>
            {secondsLeft > 0
              ? `Risposta automatica tra ${secondsLeft}s`
              : 'In scadenza…'}
          </span>
          {pending > 1 && (
            <span className="cc-prompt-queue">
              {pending - 1} {pending - 1 === 1 ? 'altra in attesa' : 'altre in attesa'}
            </span>
          )}
        </footer>
      </section>
    </div>
  );
}

function useCountdown(expiresAt: string): number {
  const [left, setLeft] = useState(() => secondsRemaining(expiresAt));

  useEffect(() => {
    const tick = () => setLeft(secondsRemaining(expiresAt));
    tick();
    const timer = setInterval(tick, 1_000);
    return () => clearInterval(timer);
  }, [expiresAt]);

  return left;
}

function secondsRemaining(expiresAt: string): number {
  const deadline = Date.parse(expiresAt);
  if (!Number.isFinite(deadline)) return 0;
  return Math.max(0, Math.ceil((deadline - Date.now()) / 1_000));
}
