import { useTranslation } from 'react-i18next';
import { formatTime, statusLabel } from '../../shared/lib/labels';
import type { CallWaitingNotice } from '../../shared/types';

type Props = {
  notices: CallWaitingNotice[];
  onDismiss: (id: string) => void;
};

function fullName(firstName: string | null, lastName: string | null): string {
  return [firstName, lastName].filter(Boolean).join(' ').trim();
}

export function CallWaitingBanner({ notices, onDismiss }: Props) {
  const { t } = useTranslation();

  if (notices.length === 0) {
    return null;
  }

  return (
    <>
      {notices.map((notice) => {
        const name =
          fullName(notice.firstName, notice.lastName) ||
          notice.callerName ||
          notice.phone;
        const reference =
          notice.externalRef ?? (notice.caseId !== null ? `#${notice.caseId}` : null);
        const headline = notice.queueDn
          ? t('shell.callWaiting.headlineQueued', {
              phone: notice.phone,
              code: notice.queueDn,
            })
          : notice.handledByExtension
            ? t('shell.callWaiting.headlineHandled', {
                phone: notice.phone,
                name: notice.handledByName ?? notice.handledByExtension,
                extension: notice.handledByExtension,
              })
            : t('shell.callWaiting.headlineUnknown', { phone: notice.phone });

        return (
          <div key={notice.id} className="cc-call-banner is-waiting" role="status">
            <span className="cc-dot" aria-hidden="true" />
            <div className="cc-call-banner-main">
              <strong>{headline}</strong>
              <span>
                {name}
                {reference
                  ? ` · ${t('shell.incoming.caseRef', { ref: reference })}`
                  : ` · ${t('shell.incoming.unknownNumber')}`}
                {notice.caseStatus ? ` · ${statusLabel(notice.caseStatus)}` : ''}
                {' · '}
                <span className="cc-mono">{formatTime(notice.atUtc)}</span>
              </span>
            </div>
            <div className="cc-call-banner-actions">
              {notice.caseId !== null ? (
                <a className="cc-primary cc-small" href={`#/cases/${notice.caseId}`}>
                  {t('shell.incoming.openCase')}
                </a>
              ) : null}
              <button
                type="button"
                className="cc-secondary cc-small"
                onClick={() => onDismiss(notice.id)}
              >
                {t('common.close')}
              </button>
            </div>
          </div>
        );
      })}
    </>
  );
}
