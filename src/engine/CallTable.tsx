import {
  CALL_DISPOSITION_LABELS,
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

function statusClass(disposition: string | null | undefined, status: string): string {
  const value = disposition ?? status;
  if (value === 'Answered' || value === 'Active') {
    return 'cc-badge cc-badge-info';
  }
  if (value === 'Rejected' || value === 'Busy' || value === 'Failed') {
    return 'cc-badge cc-badge-danger';
  }
  if (value === 'Voicemail' || value === 'Ended') {
    return 'cc-badge cc-badge-muted';
  }
  return 'cc-badge';
}

function durationDetails(record: CallRecord): string[] {
  const parts: string[] = [];
  if (record.queueWaitSeconds !== null && record.queueWaitSeconds !== undefined) {
    parts.push(
      `coda${record.queueDn ? ` ${record.queueDn}` : ''} ${formatDuration(record.queueWaitSeconds)}`,
    );
  }
  if (record.ringSeconds !== null && record.ringSeconds !== undefined) {
    parts.push(`squillo ${formatDuration(record.ringSeconds)}`);
  }
  if (record.talkSeconds !== null && record.talkSeconds !== undefined) {
    parts.push(`voce ${formatDuration(record.talkSeconds)}`);
  }
  return parts;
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
            records.map((record) => {
              const dispositionLabel = record.disposition
                ? (CALL_DISPOSITION_LABELS[record.disposition] ?? record.disposition)
                : (CALL_STATUS_LABELS[record.status] ?? record.status);
              const details = durationDetails(record);

              return (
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
                    <span className={statusClass(record.disposition, record.status)}>
                      {dispositionLabel}
                    </span>
                    {record.terminationReason ? (
                      <small className="cc-muted" title={record.terminationReason}>
                        {record.terminationReason}
                      </small>
                    ) : record.error ? (
                      <small className="cc-muted">{record.error}</small>
                    ) : null}
                  </td>
                  <td className="cc-num">
                    {formatDuration(record.durationSeconds)}
                    {details.length > 0 ? (
                      <small className="cc-muted">{details.join(' · ')}</small>
                    ) : null}
                  </td>
                </tr>
              );
            })
          )}
        </tbody>
      </table>
    </div>
  );
}
