import { useTranslation } from 'react-i18next';
import { formatDateTime, noteVisibilityLabel } from '../../shared/lib/labels';
import type { CaseNote } from '../../shared/types';

type NoteVisibility = 'Internal' | 'External';

type Props = {
  notes: CaseNote[];
  meId: number | null;
  compact?: boolean;
};

export function CaseNoteList({ notes, meId, compact = false }: Props) {
  const { t } = useTranslation();

  if (notes.length === 0) {
    return <p className="cc-muted cc-small-text">{t('caseDetail.diary.empty')}</p>;
  }

  return (
    <ul className={`cc-notes${compact ? ' cc-notes-compact' : ''}`}>
      {notes.map((note) => {
        const visibility = note.visibility as NoteVisibility;
        return (
          <li key={note.id} className="cc-note">
            <div className="cc-note-meta">
              <strong>
                {note.authorOperatorId === meId
                  ? t('caseDetail.diary.authorYou', {
                      name: note.authorName ?? t('common.you'),
                    })
                  : (note.authorName ?? t('caseDetail.diary.operatorFallback'))}
              </strong>
              <time dateTime={note.createdAtUtc} className="cc-mono">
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
  );
}
