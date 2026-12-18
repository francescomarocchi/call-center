import { type FormEvent, useEffect, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../shared/api';
import { createCaseNote } from './api';
import { CaseNoteList } from './CaseNoteList';
import { MAX_NOTE_LENGTH } from '../../shared/lib/constants';
import type { CaseNote } from '../../shared/types';

type NoteVisibility = 'Internal' | 'External';

type Props = {
  open: boolean;
  caseId: number;
  notes: CaseNote[];
  loading: boolean;
  readOnly: boolean;
  meId: number | null;
  onCreated: (note: CaseNote) => void;
  onClose: () => void;
};

export function CaseDiaryDialog({
  open,
  caseId,
  notes,
  loading,
  readOnly,
  meId,
  onCreated,
  onClose,
}: Props) {
  const { t } = useTranslation();
  const [draft, setDraft] = useState('');
  const [visibility, setVisibility] = useState<NoteVisibility>('Internal');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) {
      return;
    }

    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !saving) {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose, open, saving]);

  useEffect(() => {
    if (open) {
      setError(null);
    }
  }, [open]);

  if (!open) {
    return null;
  }

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    const body = draft.trim();
    if (!body || saving || readOnly) {
      return;
    }

    setSaving(true);
    setError(null);
    try {
      const created = await createCaseNote(caseId, body, visibility);
      onCreated(created);
      setDraft('');
    } catch (saveError) {
      setError(errorMessage(saveError));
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
      <section
        className="cc-diary-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="case-diary-title"
      >
        <header className="cc-history-head">
          <div>
            <p className="cc-rail-label">{t('caseDetail.diary.subtitle')}</p>
            <h2 id="case-diary-title">{t('caseDetail.diary.title')}</h2>
          </div>
          <button
            type="button"
            className="cc-link cc-history-close"
            aria-label={t('caseDetail.diary.close')}
            title={t('caseDetail.diary.close')}
            onClick={onClose}
          >
            ×
          </button>
        </header>

        <div className="cc-diary-dialog-body">
          <div
            className="cc-note-toggle"
            role="group"
            aria-label={t('caseDetail.diary.typeAria')}
          >
            <button
              type="button"
              className={visibility === 'Internal' ? 'is-active' : ''}
              aria-pressed={visibility === 'Internal'}
              onClick={() => setVisibility('Internal')}
            >
              {t('caseDetail.diary.internal')}
            </button>
            <button
              type="button"
              className={visibility === 'External' ? 'is-active' : ''}
              aria-pressed={visibility === 'External'}
              onClick={() => setVisibility('External')}
            >
              {t('caseDetail.diary.external')}
            </button>
          </div>
          <p className="cc-muted cc-note-hint">
            {readOnly
              ? t('caseDetail.diary.readOnly')
              : visibility === 'Internal'
                ? t('caseDetail.diary.internalHint')
                : t('caseDetail.diary.externalHint')}
          </p>

          <form className="cc-note-form" onSubmit={handleSubmit}>
            <textarea
              // eslint-disable-next-line jsx-a11y/no-autofocus
              autoFocus
              value={draft}
              onChange={(event) => setDraft(event.target.value)}
              placeholder={t('caseDetail.diary.placeholder')}
              rows={3}
              maxLength={MAX_NOTE_LENGTH}
              disabled={saving || readOnly}
            />
            <div className="cc-note-form-actions">
              <span className="cc-muted">
                {draft.length}/{MAX_NOTE_LENGTH}
              </span>
              <button
                type="submit"
                className="cc-primary cc-small"
                disabled={saving || readOnly || !draft.trim()}
              >
                {saving ? t('common.saving') : t('caseDetail.diary.add')}
              </button>
            </div>
          </form>

          {error ? <div className="cc-alert">{error}</div> : null}

          <div className="cc-diary-dialog-notes">
            {loading ? (
              <p className="cc-muted">{t('caseDetail.diary.loading')}</p>
            ) : (
              <CaseNoteList notes={notes} meId={meId} />
            )}
          </div>
        </div>
      </section>
    </div>,
    document.body,
  );
}
