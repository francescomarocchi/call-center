import { type FormEvent, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../shared/api';
import { listInsurances } from './api';
import { LanguageToggle } from '../../shared/components';
import { useEngineStore } from '../../shared/store';
import type { Insurance } from '../../shared/types';

export function Activation() {
  const { t } = useTranslation();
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
      <div className="cc-auth-top">
        <LanguageToggle />
      </div>
      <form className="cc-card cc-login" onSubmit={handleSubmit}>
        <div className="cc-brand">
          <span className="cc-brand-mark">{t('app.brandMark')}</span>
          <div>
            <strong>{t('app.title')}</strong>
            <small>{t('activation.station')}</small>
          </div>
        </div>

        <h1>{t('activation.title')}</h1>
        <p className="cc-muted">{t('activation.description')}</p>

        {loadError ?? storeError ? (
          <div className="cc-alert">{loadError ?? storeError}</div>
        ) : null}

        <label className="cc-field">
          <span>{t('activation.company')}</span>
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
          <span>{t('activation.extension')}</span>
          <input
            className="cc-input-mono"
            inputMode="numeric"
            value={extension}
            onChange={(event) => setExtension(event.target.value)}
            placeholder={t('activation.extensionPlaceholder')}
          />
          <small className="cc-muted">{t('activation.extensionHint')}</small>
        </label>

        <button className="cc-primary" type="submit" disabled={submitting || loading}>
          {submitting ? t('activation.submitting') : t('activation.submit')}
        </button>
      </form>
    </div>
  );
}
