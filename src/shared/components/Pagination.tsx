import { useTranslation } from 'react-i18next';

type Props = {
  page: number;
  total: number;
  pageSize: number;
  disabled?: boolean;
  onChange: (page: number) => void;
};

export function Pagination({ page, total, pageSize, disabled = false, onChange }: Props) {
  const { t } = useTranslation();
  const pageCount = Math.max(1, Math.ceil(total / pageSize));
  const current = Math.min(Math.max(1, page), pageCount);
  const unit = t('pagination.call', { count: total });

  return (
    <nav className="cc-pagination" aria-label={t('pagination.aria')}>
      <button
        type="button"
        className="cc-secondary cc-small"
        disabled={disabled || current <= 1}
        onClick={() => onChange(current - 1)}
      >
        {t('pagination.previous')}
      </button>
      <span className="cc-muted">
        {t('pagination.page', { page: current, pageCount, total, unit })}
      </span>
      <button
        type="button"
        className="cc-secondary cc-small"
        disabled={disabled || current >= pageCount}
        onClick={() => onChange(current + 1)}
      >
        {t('pagination.next')}
      </button>
    </nav>
  );
}
