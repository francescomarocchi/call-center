import { type FormEvent, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../shared/api';
import { updateCaseAddress } from './api';
import type { CaseItem } from '../../shared/types';

type Props = {
  caseItem: CaseItem;
  readOnly: boolean;
  onUpdated: (updated: CaseItem) => void;
};

export function CaseAddressEditor({ caseItem, readOnly, onUpdated }: Props) {
  const { t } = useTranslation();
  const [editing, setEditing] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const hasStructured = Boolean(caseItem.addressStreet || caseItem.addressCity);
  const initialStreet =
    caseItem.addressStreet ?? (hasStructured ? '' : (caseItem.address ?? ''));
  const [street, setStreet] = useState(initialStreet);
  const [houseNumber, setHouseNumber] = useState(caseItem.addressHouseNumber ?? '');
  const [city, setCity] = useState(caseItem.addressCity ?? '');
  const [province, setProvince] = useState(caseItem.addressProvince ?? '');
  const [postalCode, setPostalCode] = useState(caseItem.addressPostalCode ?? '');
  const [country, setCountry] = useState(caseItem.addressCountry ?? 'Italia');

  useEffect(() => {
    setStreet(
      caseItem.addressStreet ?? (hasStructured ? '' : (caseItem.address ?? '')),
    );
    setHouseNumber(caseItem.addressHouseNumber ?? '');
    setCity(caseItem.addressCity ?? '');
    setProvince(caseItem.addressProvince ?? '');
    setPostalCode(caseItem.addressPostalCode ?? '');
    setCountry(caseItem.addressCountry ?? 'Italia');
  }, [
    caseItem.id,
    caseItem.address,
    caseItem.addressStreet,
    caseItem.addressHouseNumber,
    caseItem.addressCity,
    caseItem.addressProvince,
    caseItem.addressPostalCode,
    caseItem.addressCountry,
    hasStructured,
  ]);
  const displayAddress = hasStructured
    ? formatStructured(caseItem)
    : caseItem.address;

  const geocodingWarning = geocodingMessage(caseItem.geocodingStatus, t);
  const geocodingFailed =
    caseItem.geocodingStatus &&
    caseItem.geocodingStatus !== 'Success' &&
    caseItem.geocodingStatus !== 'Pending';

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (saving || !street.trim() || !city.trim()) {
      return;
    }
    setSaving(true);
    setError(null);
    try {
      const updated = await updateCaseAddress(caseItem.id, {
        street: street.trim(),
        houseNumber: houseNumber.trim() || null,
        city: city.trim(),
        province: province.trim() || null,
        postalCode: postalCode.trim() || null,
        country: country.trim() || 'Italia',
      });
      onUpdated(updated);
      setEditing(false);
    } catch (saveError) {
      setError(errorMessage(saveError));
    } finally {
      setSaving(false);
    }
  }

  function handleCancel() {
    setEditing(false);
    setError(null);
    setStreet(initialStreet);
    setHouseNumber(caseItem.addressHouseNumber ?? '');
    setCity(caseItem.addressCity ?? '');
    setProvince(caseItem.addressProvince ?? '');
    setPostalCode(caseItem.addressPostalCode ?? '');
    setCountry(caseItem.addressCountry ?? 'Italia');
  }

  return (
    <div className="cc-address-block">
      <div className="cc-address-value">
        {displayAddress ?? t('caseDetail.context.addressMissing')}
      </div>

      {!editing ? (
        <div className="cc-address-meta">
          <div className="cc-address-status">
            {geocodingFailed ? (
              <span
                className="cc-badge cc-badge-warn"
                title={caseItem.geocodingError ?? undefined}
              >
                {geocodingWarning}
              </span>
            ) : caseItem.geocodingStatus === 'Success' &&
              caseItem.latitude !== null &&
              caseItem.longitude !== null ? (
              <>
                <span
                  className="cc-address-geo"
                  title={`${caseItem.geocodingProvider ?? ''}${caseItem.geocodingAccuracy ? ` · ${caseItem.geocodingAccuracy}` : ''}`}
                >
                  {t('caseDetail.address.geocoded')}
                </span>
                <span className="cc-address-coords">
                  {caseItem.latitude.toFixed(4)}, {caseItem.longitude.toFixed(4)}
                </span>
              </>
            ) : null}
            {!hasStructured && caseItem.address && !readOnly ? (
              <span className="cc-address-legacy">
                {t('caseDetail.address.legacyHint')}
              </span>
            ) : null}
          </div>
          <button
            type="button"
            className="cc-link cc-address-edit"
            onClick={() => setEditing(true)}
            disabled={readOnly}
            title={readOnly ? t('caseDetail.address.editBlocked') : undefined}
          >
            {t('caseDetail.address.edit')}
          </button>
        </div>
      ) : null}

      {caseItem.workshopSelectionStale ? (
        <div className="cc-alert cc-alert-warn cc-small-text" role="status">
          {t('caseDetail.address.staleSelection')}
        </div>
      ) : null}

      {editing ? (
        <form className="cc-address-form" onSubmit={handleSubmit}>
          <p className="cc-rail-label">{t('caseDetail.address.title')}</p>
          <div className="cc-address-grid">
            <label className="cc-field">
              <span>{t('caseDetail.address.street')}</span>
              <input
                value={street}
                onChange={(event) => setStreet(event.target.value)}
                required
                maxLength={256}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('caseDetail.address.houseNumber')}</span>
              <input
                value={houseNumber}
                onChange={(event) => setHouseNumber(event.target.value)}
                maxLength={32}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('caseDetail.address.city')}</span>
              <input
                value={city}
                onChange={(event) => setCity(event.target.value)}
                required
                maxLength={128}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('caseDetail.address.province')}</span>
              <input
                value={province}
                onChange={(event) => setProvince(event.target.value)}
                maxLength={64}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('caseDetail.address.postalCode')}</span>
              <input
                value={postalCode}
                onChange={(event) => setPostalCode(event.target.value)}
                maxLength={16}
                disabled={saving}
              />
            </label>
            <label className="cc-field">
              <span>{t('caseDetail.address.country')}</span>
              <input
                value={country}
                onChange={(event) => setCountry(event.target.value)}
                maxLength={64}
                disabled={saving}
              />
            </label>
          </div>
          {error ? <div className="cc-alert">{error}</div> : null}
          <div className="cc-address-actions">
            <button
              type="button"
              className="cc-secondary cc-small"
              onClick={handleCancel}
              disabled={saving}
            >
              {t('common.cancel')}
            </button>
            <button
              type="submit"
              className="cc-primary cc-small"
              disabled={saving || !street.trim() || !city.trim()}
            >
              {saving ? t('caseDetail.address.saving') : t('caseDetail.address.save')}
            </button>
          </div>
        </form>
      ) : null}
    </div>
  );
}

function formatStructured(item: CaseItem): string {
  const street = [item.addressStreet, item.addressHouseNumber].filter(Boolean).join(' ');
  const city = [item.addressPostalCode, item.addressCity].filter(Boolean).join(' ');
  return [street, city, item.addressProvince, item.addressCountry]
    .filter((part) => Boolean(part && part.trim()))
    .join(', ');
}

function geocodingMessage(
  status: string | null,
  t: (key: string) => string,
): string {
  switch (status) {
    case 'NotFound':
      return t('caseDetail.address.geocodingNotFound');
    case 'Disabled':
      return t('caseDetail.address.geocodingDisabled');
    case 'Pending':
      return t('caseDetail.address.geocodingPending');
    default:
      return t('caseDetail.address.geocodingFailed');
  }
}
