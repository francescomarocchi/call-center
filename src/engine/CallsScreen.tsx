import { useEffect, useState } from 'react';
import { CallTable } from './CallTable';
import { errorMessage, listCalls } from './api';
import { useEngineStore } from './store';
import type { CallRecord } from './types';

export function CallsScreen() {
  const callsRevision = useEngineStore((s) => s.callsRevision);
  const [direction, setDirection] = useState<'Outbound' | 'Inbound' | ''>('Outbound');
  const [records, setRecords] = useState<CallRecord[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    setLoading(true);
    setError(null);

    listCalls({ direction: direction || undefined, take: 200 })
      .then((items) => {
        if (active) {
          setRecords(items);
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

  return (
    <>
      <div className="cc-title-row">
        <div>
          <h1>Chiamate</h1>
          <p className="cc-muted">
            Chiamate registrate da questa postazione, in ordine di data.
          </p>
        </div>
      </div>

      <div className="cc-toolbar">
        <label className="cc-field cc-field-inline">
          <span>Vista</span>
          <select
            value={direction}
            onChange={(event) => setDirection(event.target.value as 'Outbound' | 'Inbound' | '')}
          >
            <option value="Outbound">Effettuate</option>
            <option value="Inbound">Ricevute</option>
            <option value="">Tutte</option>
          </select>
        </label>
      </div>

      {error ? <div className="cc-alert">{error}</div> : null}

      <CallTable records={records} loading={loading} showCase />
    </>
  );
}
