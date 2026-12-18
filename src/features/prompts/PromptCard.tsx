import { type FormEvent, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { statusLabel } from '../../shared/lib/labels';
import { navigate } from '../../shared/lib/routing';
import { useEngineStore } from '../../shared/store';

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
  const { t } = useTranslation();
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

  async function receiveWithCase(item: PromptCase) {
    if (!extension) {
      return;
    }
    const sent = await answerPrompt(extension, item.id);
    if (sent) {
      navigate({ name: 'case', id: item.id });
    }
  }

  function receiveWithoutCase() {
    if (extension) {
      void answerPrompt(extension, null);
    }
  }

  function submitCustom(event: FormEvent) {
    event.preventDefault();
    if (custom.trim()) {
      void answerPrompt(custom.trim(), null);
    }
  }

  return createPortal(
    <div className="cc-prompt-backdrop">
      <section
        className="cc-prompt"
        role="dialog"
        aria-modal="true"
        aria-live="assertive"
        aria-label={prompt.title}
      >
        <div className="cc-prompt-head">
          <span>{selectingCase ? t('prompt.arriving') : t('prompt.incoming')}</span>
          <span className="cc-badge cc-badge-info">
            {selectingCase ? t('prompt.ringing') : t('prompt.waiting')}
          </span>
        </div>

        <strong className="cc-prompt-title">{prompt.title}</strong>
        <p className="cc-prompt-question">{prompt.question}</p>
        {caller ? <p className="cc-muted">{t('prompt.caller', { caller })}</p> : null}

        {error ? <div className="cc-alert">{error}</div> : null}

        {cases.length > 0 ? (
          <div className="cc-prompt-cases">
            {cases.map((item) => (
              <button
                key={item.id}
                type="button"
                className="cc-prompt-case"
                disabled={busy || !extension}
                onClick={() => void receiveWithCase(item)}
              >
                <span className="cc-prompt-case-main">
                  <strong className="cc-mono">{item.externalRef ?? `#${item.id}`}</strong>
                  <span>
                    {item.lastName} {item.firstName}
                  </span>
                  <small className="cc-muted">
                    {statusLabel(item.status)}
                    {item.assignedOperatorName
                      ? ` · ${item.assignedOperatorName}`
                      : ` · ${t('prompt.unassigned')}`}
                  </small>
                </span>
                <span className="cc-prompt-case-action">
                  {selectingCase ? t('prompt.selectCase') : t('prompt.receiveWithCase')}
                </span>
              </button>
            ))}
          </div>
        ) : (
          <p className="cc-muted">{t('prompt.noCases')}</p>
        )}

        <div className="cc-prompt-actions">
          <button
            type="button"
            className="cc-primary"
            disabled={busy || !extension}
            onClick={receiveWithoutCase}
          >
            {selectingCase ? t('prompt.noCase') : t('prompt.receiveWithoutCase')}
          </button>
          <button
            type="button"
            className="cc-secondary"
            disabled={busy}
            onClick={() => void answerPrompt('__decline__', null)}
          >
            {selectingCase ? t('prompt.close') : t('prompt.decline')}
          </button>
        </div>

        {prompt.allowCustom ? (
          <form className="cc-prompt-custom" onSubmit={submitCustom}>
            <input
              value={custom}
              onChange={(event) => setCustom(event.target.value)}
              placeholder={t('prompt.customPlaceholder')}
              autoFocus
            />
            <button type="submit" className="cc-secondary cc-small" disabled={busy || !custom.trim()}>
              {t('prompt.send')}
            </button>
          </form>
        ) : null}

        <p className="cc-muted cc-prompt-hint">
          {selectingCase ? t('prompt.hintSelecting') : t('prompt.hintWaiting')}
        </p>
      </section>
    </div>,
    document.body,
  );
}
