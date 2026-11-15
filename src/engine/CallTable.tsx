import {
  CALL_STATUS_LABELS,
  DIRECTION_LABELS,
  formatDateTime,
  formatDuration,
} from './labels';
import type { CallRecord } from './types';

type Props = {
  records: CallRecord[];
  loading?: boolean;
  showCase?: boolean;
};

function statusClass(status: string): string {
  if (status === 'Failed') {
    return 'cc-badge cc-badge-danger';
  }
  if (status === 'Active') {
    return 'cc-badge cc-badge-info';
  }
  if (status === 'Ended') {
    return 'cc-badge cc-badge-muted';
  }
  return 'cc-badge';
}

export function CallTable({ records, loading = false, showCase = false }: Props) {
  return (
    <div className="cc-table-wrap">
      <table className="cc-table cc-call-table">
        <thead>
          <tr>
            <th>Data</th>
            <th>Direzione</th>
            {showCase ? <th>Pratica / cittadino</th> : null}
            <th>Telefono</th>
            <th>Operatore</th>
            <th>Stato</th>
            <th>Durata</th>
          </tr>
        </thead>
        <tbody>
          {loading ? (
            <tr>
              <td colSpan={showCase ? 7 : 6} className="cc-empty">
                Caricamento…
              </td>
            </tr>
          ) : records.length === 0 ? (
            <tr>
              <td colSpan={showCase ? 7 : 6} className="cc-empty">
                Nessuna chiamata.
              </td>
            </tr>
          ) : (
            records.map((record) => (
              <tr key={record.id}>
                <td>{formatDateTime(record.startedAtUtc)}</td>
                <td>
                  <span className={record.direction === 'Outbound' ? 'cc-badge' : 'cc-badge cc-badge-info'}>
                    {DIRECTION_LABELS[record.direction] ?? record.direction}
                  </span>
                </td>
                {showCase ? (
                  <td>
                    {record.caseId ? (
                      <a className="cc-link" href={`#/cases/${record.caseId}`}>
                        {record.externalRef ?? `#${record.caseId}`}
                      </a>
                    ) : (
                      <span className="cc-muted">—</span>
                    )}
                    <small className="cc-muted">
                      {record.lastName ?? ''} {record.firstName ?? ''}
                    </small>
                  </td>
                ) : null}
                <td>
                  <a className="cc-phone" href={`tel:${record.phone}`}>
                    {record.phone}
                  </a>
                </td>
                <td>
                  {record.operatorName ?? <span className="cc-muted">—</span>}
                  <small className="cc-muted">int. {record.extension || '—'}</small>
                </td>
                <td>
                  <span className={statusClass(record.status)}>
                    {CALL_STATUS_LABELS[record.status] ?? record.status}
                  </span>
                  {record.error ? <small className="cc-muted">{record.error}</small> : null}
                </td>
                <td className="cc-num">{formatDuration(record.durationSeconds)}</td>
              </tr>
            ))
          )}
        </tbody>
      </table>
    </div>
  );
}
