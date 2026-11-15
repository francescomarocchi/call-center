import { type FormEvent, useEffect, useState } from 'react';
import { errorMessage, listInsurances } from './api';
import { useEngineStore } from './store';
import type { Insurance } from './types';

export function Activation() {
  const activate = useEngineStore((s) => s.activate);
  const storeError = useEngineStore((s) => s.error);
  const [insurances, setInsurances] = useState<Insurance[]>([]);
  const [insuranceCode, setInsuranceCode] = useState('');
  const [extension, setExtension] = useState('');
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  useEffect(() => {
    let active = true;
    listInsurances()
      .then((items) => {
        if (!active) {
          return;
        }
        setInsurances(items);
        setInsuranceCode(items[0]?.code ?? '');
      })
      .catch((error) => {
        if (active) {
          setLoadError(errorMessage(error));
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
  }, []);

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (!insuranceCode || !extension.trim()) {
      return;
    }
    setSubmitting(true);
    await activate(insuranceCode, extension.trim());
    setSubmitting(false);
  }

  return (
    <div className="cc-centered">
      <form className="cc-card cc-login" onSubmit={handleSubmit}>
        <div className="cc-brand">
          <span className="cc-brand-mark">MCS</span>
          <div>
            <strong>MyCarSafe · Call Center</strong>
            <small>Configura la postazione</small>
          </div>
        </div>

        <h1>La tua postazione</h1>
        <p className="cc-muted">
          Seleziona la compagnia e inserisci l’interno che usi oggi. Lo storico degli interni
          resta salvato; le pratiche mostrate saranno quelle della compagnia scelta.
        </p>

        {loadError ?? storeError ? (
          <div className="cc-alert">{loadError ?? storeError}</div>
        ) : null}

        <label className="cc-field">
          <span>Compagnia</span>
          <select
            value={insuranceCode}
            onChange={(event) => setInsuranceCode(event.target.value)}
            disabled={loading || insurances.length === 0}
          >
            {insurances.map((insurance) => (
              <option key={insurance.id} value={insurance.code}>
                {insurance.name} ({insurance.code})
              </option>
            ))}
          </select>
        </label>

        <label className="cc-field">
          <span>Interno di oggi</span>
          <input
            inputMode="numeric"
            value={extension}
            onChange={(event) => setExtension(event.target.value)}
            placeholder="es. 201"
          />
          <small className="cc-muted">2-6 cifre. Puoi cambiarlo ogni giorno.</small>
        </label>

        <button className="cc-primary" type="submit" disabled={submitting || loading}>
          {submitting ? 'Salvataggio…' : 'Inizia'}
        </button>
      </form>
    </div>
  );
}
