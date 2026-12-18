import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { CallTable } from './CallTable';
import { Pagination } from '../../shared/components';
import { errorMessage } from '../../shared/api';
import { listCalls } from './api';
import { DEFAULT_PAGE_SIZE, MAX_FETCH_LIMIT } from '../../shared/lib/constants';
import { readStringPreference, writePreference } from '../../shared/lib/preferences';
import { useEngineStore } from '../../shared/store';
import type { CallRecord } from '../../shared/types';

const PAGE_SIZE = DEFAULT_PAGE_SIZE;
const FETCH_LIMIT = MAX_FETCH_LIMIT;
const CALL_DIRECTIONS = ['Outbound', 'Inbound', ''] as const;
type CallDirection = (typeof CALL_DIRECTIONS)[number];

export function CallsScreen() {
  const { t } = useTranslation();
  const callsRevision = useEngineStore((s) => s.callsRevision);
  const [direction, setDirection] = useState<CallDirection>(() =>
    readStringPreference('callsDirection', CALL_DIRECTIONS, 'Outbound'),
  );
  const [page, setPage] = useState(1);
  const [allRecords, setAllRecords] = useState<CallRecord[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    setLoading(true);
    setError(null);

    listCalls({ direction: direction || undefined, take: FETCH_LIMIT })
      .then((items) => {
        if (active) {
          setAllRecords(items);
          const pageCount = Math.max(1, Math.ceil(items.length / PAGE_SIZE));
          setPage((current) => Math.min(current, pageCount));
        }
      })
      .catch((loadError) => {
        if (active) {
          setError(errorMessage(loadError));
        }
      })
      .finally(() => {
        if (active) {
          setLoading(false);
        }
      });

    return () => {
      active = false;
    };
  }, [direction, callsRevision]);

  const records = allRecords.slice((page - 1) * PAGE_SIZE, page * PAGE_SIZE);

  return (
    <>
      <div className="cc-title-row">
        <div>
          <h1>{t('calls.title')}</h1>
          <p className="cc-muted">{t('calls.description')}</p>
        </div>
      </div>

      <div className="cc-toolbar">
        <label className="cc-field cc-field-inline">
          <span>{t('calls.view')}</span>
          <select
            value={direction}
            onChange={(event) => {
              const next = event.target.value as CallDirection;
              setDirection(next);
              writePreference('callsDirection', next);
              setPage(1);
            }}
          >
            <option value="Outbound">{t('calls.outbound')}</option>
            <option value="Inbound">{t('calls.inbound')}</option>
            <option value="">{t('calls.all')}</option>
          </select>
        </label>
      </div>

      {error ? <div className="cc-alert">{error}</div> : null}

      <CallTable records={records} loading={loading} showCase />
      <Pagination page={page} total={allRecords.length} pageSize={PAGE_SIZE} disabled={loading} onChange={setPage} />
    </>
  );
}
