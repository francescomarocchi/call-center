import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import {
  callDispositionLabel,
  callStatusLabel,
  callSummaryLabel,
  directionLabel,
  formatDateTime,
  formatDuration,
} from '../../shared/lib/labels';
import type { CallRecord } from '../../shared/types';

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

function durationDetails(record: CallRecord, t: TFunction): string[] {
  const parts: string[] = [];
  if (record.queueWaitSeconds !== null && record.queueWaitSeconds !== undefined) {
    parts.push(
      t('callTable.queue', {
        dn: record.queueDn ? ` ${record.queueDn}` : '',
        duration: formatDuration(record.queueWaitSeconds),
      }),
    );
  }
  if (record.ringSeconds !== null && record.ringSeconds !== undefined) {
    parts.push(t('callTable.ring', { duration: formatDuration(record.ringSeconds) }));
  }
  if (record.talkSeconds !== null && record.talkSeconds !== undefined) {
    parts.push(t('callTable.talk', { duration: formatDuration(record.talkSeconds) }));
  }
  return parts;
}

export function CallTable({ records, loading = false, showCase = false }: Props) {
  const { t } = useTranslation();

  return (
    <div className="cc-table-wrap">
      <table className="cc-table cc-call-table">
        <thead>
          <tr>
            <th>{t('callTable.date')}</th>
            <th>{t('callTable.direction')}</th>
            {showCase ? <th>{t('callTable.case')}</th> : null}
            <th>{t('callTable.phone')}</th>
            <th>{t('callTable.operator')}</th>
            <th>{t('callTable.status')}</th>
            <th>{t('callTable.summary')}</th>
            <th>{t('callTable.duration')}</th>
          </tr>
        </thead>
        <tbody>
          {loading ? (
            <tr>
              <td colSpan={showCase ? 8 : 7} className="cc-empty">
                {t('common.loading')}
              </td>
            </tr>
          ) : records.length === 0 ? (
            <tr>
              <td colSpan={showCase ? 8 : 7} className="cc-empty">
                {t('callTable.empty')}
              </td>
            </tr>
          ) : (
            records.map((record) => {
              const dispositionLabel = record.disposition
                ? callDispositionLabel(record.disposition)
                : callStatusLabel(record.status);
              const details = durationDetails(record, t);

              return (
                <tr key={record.id}>
                  <td className="cc-mono">{formatDateTime(record.startedAtUtc)}</td>
                  <td>
                    <span className={record.direction === 'Outbound' ? 'cc-badge' : 'cc-badge cc-badge-info'}>
                      {directionLabel(record.direction)}
                    </span>
                  </td>
                  {showCase ? (
                    <td>
                      {record.caseId ? (
                        <a className="cc-link cc-mono" href={`#/cases/${record.caseId}`}>
                          {record.externalRef ?? `#${record.caseId}`}
                        </a>
                      ) : (
                        <span className="cc-muted">{t('common.dash')}</span>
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
                    {record.operatorName ?? <span className="cc-muted">{t('common.dash')}</span>}
                    <small className="cc-muted cc-mono">
                      {t('callTable.extension', {
                        extension: record.extension || t('common.dash'),
                      })}
                    </small>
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
                  <td className="cc-call-summary">
                    {record.summary ? (
                      <>
                        <span className="cc-badge cc-badge-muted">
                          {callSummaryLabel(record.summary)}
                        </span>
                        {record.summaryNote ? (
                          <small className="cc-muted cc-call-summary-note" title={record.summaryNote}>
                            {record.summaryNote}
                          </small>
                        ) : null}
                      </>
                    ) : (
                      <span className="cc-muted">{t('common.dash')}</span>
                    )}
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
