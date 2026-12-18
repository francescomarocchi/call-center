import { useEffect } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { CallTable } from './CallTable';
import { Pagination } from '../../shared/components';
import type { CallRecord } from '../../shared/types';

type Props = {
  open: boolean;
  records: CallRecord[];
  loading: boolean;
  page: number;
  total: number;
  pageSize: number;
  onPageChange: (page: number) => void;
  onClose: () => void;
};

export function CallHistoryDialog({
  open,
  records,
  loading,
  page,
  total,
  pageSize,
  onPageChange,
  onClose,
}: Props) {
  const { t } = useTranslation();

  useEffect(() => {
    if (!open) {
      return;
    }

    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose, open]);

  if (!open) {
    return null;
  }

  return createPortal(
    <div
      className="cc-prompt-backdrop"
      role="presentation"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) {
          onClose();
        }
      }}
    >
      <section
        className="cc-history-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="call-history-title"
      >
        <header className="cc-history-head">
          <div>
            <p className="cc-rail-label">{t('caseDetail.history.subtitle')}</p>
            <h2 id="call-history-title">{t('caseDetail.callsTitle')}</h2>
          </div>
          <button
            type="button"
            className="cc-link cc-history-close"
            aria-label={t('caseDetail.history.close')}
            title={t('caseDetail.history.close')}
            onClick={onClose}
          >
            ×
          </button>
        </header>

        <div className="cc-history-body">
          <CallTable records={records} loading={loading} />
          <Pagination
            page={page}
            total={total}
            pageSize={pageSize}
            disabled={loading}
            onChange={onPageChange}
          />
        </div>
      </section>
    </div>,
    document.body,
  );
}
