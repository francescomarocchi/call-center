type Props = {
  page: number;
  total: number;
  pageSize: number;
  disabled?: boolean;
  onChange: (page: number) => void;
};

export function Pagination({ page, total, pageSize, disabled = false, onChange }: Props) {
  const pageCount = Math.max(1, Math.ceil(total / pageSize));
  const current = Math.min(Math.max(1, page), pageCount);

  return (
    <nav className="cc-pagination" aria-label="Paginazione">
      <button
        type="button"
        className="cc-secondary cc-small"
        disabled={disabled || current <= 1}
        onClick={() => onChange(current - 1)}
      >
        ← Precedente
      </button>
      <span className="cc-muted">
        Pagina {current} di {pageCount} · {total} {total === 1 ? 'chiamata' : 'chiamate'}
      </span>
      <button
        type="button"
        className="cc-secondary cc-small"
        disabled={disabled || current >= pageCount}
        onClick={() => onChange(current + 1)}
      >
        Successiva →
      </button>
    </nav>
  );
}
