import { useCallback, useEffect, useMemo, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../shared/api';
import { getCaseCarbodyshops } from './api';
import { CarbodyshopMap } from './CarbodyshopMap';
import { CarbodyshopSlotsPanel } from './CarbodyshopSlotsPanel';
import type {
  CaseCarbodyshopsResponse,
  CaseItem,
  EligibleCarbodyshop,
} from '../../shared/types';

type Props = {
  caseItem: CaseItem;
  readOnly: boolean;
  onClose: () => void;
  onCaseUpdated: (updated: CaseItem) => void;
};

export function CarbodyshopsDialog({
  caseItem,
  readOnly,
  onClose,
  onCaseUpdated,
}: Props) {
  const { t } = useTranslation();
  const [data, setData] = useState<CaseCarbodyshopsResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [activeShopId, setActiveShopId] = useState<number | null>(
    caseItem.carbodyshopId,
  );

  const load = useCallback(async () => {
    setError(null);
    setLoading(true);
    try {
      const response = await getCaseCarbodyshops(caseItem.id);
      setData(response);
    } catch (loadError) {
      setError(errorMessage(loadError));
    } finally {
      setLoading(false);
    }
  }, [caseItem.id]);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  const shops = data?.carbodyshops ?? [];
  const warnings = data?.warnings ?? [];
  const maxDistanceKm = data?.maxDistanceKm ?? 20;
  const customerLat = data?.customerLatitude ?? caseItem.latitude;
  const customerLng = data?.customerLongitude ?? caseItem.longitude;
  const geocodingFailed =
    warnings.includes('customer_geocoding_failed') ||
    warnings.includes('customer_address_missing') ||
    Boolean(
      data?.geocodingStatus &&
        data.geocodingStatus !== 'Success' &&
        data.geocodingStatus !== 'Pending',
    );

  const activeShop = useMemo(
    () => shops.find((shop) => shop.id === activeShopId) ?? null,
    [shops, activeShopId],
  );

  const handleSelectShop = useCallback((shop: EligibleCarbodyshop) => {
    setActiveShopId(shop.id);
  }, []);

  const handleSelected = (updated: CaseItem) => {
    onCaseUpdated(updated);
    onClose();
  };

  return createPortal(
    <div
      className="cc-shops-dialog-backdrop"
      role="presentation"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) {
          onClose();
        }
      }}
    >
      <div
        className="cc-shops-dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="cc-shops-dialog-title"
      >
        <header className="cc-shops-dialog-head">
          <div>
            <h2 id="cc-shops-dialog-title">{t('carbodyshops.dialogTitle')}</h2>
            <p className="cc-muted cc-small-text">
              {t('carbodyshops.subtitle', {
                company: caseItem.insuranceCode,
                max: maxDistanceKm,
              })}
            </p>
          </div>
          <button
            type="button"
            className="cc-secondary cc-small"
            onClick={onClose}
          >
            {t('carbodyshops.close')}
          </button>
        </header>

        {warnings.includes('routing_failed') ? (
          <div className="cc-alert cc-alert-warn cc-shops-dialog-alert">
            {t('carbodyshops.routingFailed')}
          </div>
        ) : null}
        {warnings.includes('invalid_carbodyshop_slots') ? (
          <div className="cc-alert cc-alert-warn cc-shops-dialog-alert">
            {t('carbodyshops.invalidSlots')}
          </div>
        ) : null}
        {geocodingFailed && !loading ? (
          <div className="cc-alert cc-alert-warn cc-shops-dialog-alert">
            {warnings.includes('customer_address_missing')
              ? t('carbodyshops.addressMissing')
              : t('carbodyshops.geocodingFailed')}
          </div>
        ) : null}

        {loading && !data ? (
          <div className="cc-shops-dialog-state">
            <p className="cc-muted">{t('carbodyshops.loading')}</p>
          </div>
        ) : error && !data ? (
          <div className="cc-shops-dialog-state">
            <div className="cc-alert">{error}</div>
            <button
              type="button"
              className="cc-secondary cc-small"
              onClick={() => void load()}
            >
              {t('carbodyshops.retry')}
            </button>
          </div>
        ) : shops.length === 0 ? (
          <div className="cc-shops-dialog-state">
            <div className="cc-no-shops" role="status">
              <strong>{t('carbodyshops.noShops', { km: maxDistanceKm })}</strong>
              <span className="cc-muted cc-small-text">
                {t('carbodyshops.noShopsHint')}
              </span>
            </div>
          </div>
        ) : (
          <div className="cc-shops-dialog-body">
            <div className="cc-shops-dialog-main">
              {customerLat !== null && customerLng !== null ? (
                <div className="cc-shops-dialog-map">
                  <CarbodyshopMap
                    customerLatitude={customerLat}
                    customerLongitude={customerLng}
                    shops={shops}
                    selectedId={activeShopId ?? caseItem.carbodyshopId}
                    onSelectShop={handleSelectShop}
                    ariaLabel={t('carbodyshops.mapLabel')}
                  />
                </div>
              ) : null}
              <div className="cc-table-wrap cc-shops-dialog-table-wrap">
                <table className="cc-table cc-shops-table">
                  <thead>
                    <tr>
                      <th>{t('carbodyshops.table.shop')}</th>
                      <th>{t('carbodyshops.table.address')}</th>
                      <th>{t('carbodyshops.table.distance')}</th>
                      <th>{t('carbodyshops.table.duration')}</th>
                      <th>{t('carbodyshops.table.availability')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {shops.map((shop, index) => {
                      const selected = caseItem.carbodyshopId === shop.id;
                      const active = activeShopId === shop.id;
                      return (
                        <tr
                          key={shop.id}
                          className={`cc-shop-row${selected ? ' is-selected' : ''}${
                            active ? ' is-active' : ''
                          }${shop.isAvailable ? '' : ' is-unavailable'}`}
                          onClick={() => setActiveShopId(shop.id)}
                          tabIndex={0}
                          role="button"
                          onKeyDown={(event) => {
                            if (event.key === 'Enter' || event.key === ' ') {
                              event.preventDefault();
                              setActiveShopId(shop.id);
                            }
                          }}
                        >
                          <td>
                            <span className="cc-shop-number">{index + 1}</span>
                            <strong>{shop.name}</strong>
                            {selected ? (
                              <span className="cc-badge cc-badge-ok">
                                {t('carbodyshops.selected')}
                              </span>
                            ) : null}
                            {shop.contactPhone ? (
                              <small className="cc-mono">{shop.contactPhone}</small>
                            ) : null}
                          </td>
                          <td>{shop.address}</td>
                          <td className="cc-mono">
                            {t('carbodyshops.distanceValue', {
                              distance: formatKm(shop.distanceKm),
                            })}
                          </td>
                          <td className="cc-mono">
                            {t('carbodyshops.durationValue', {
                              minutes: shop.durationMinutes,
                            })}
                          </td>
                          <td>
                            <span
                              className={`cc-badge ${
                                shop.isAvailable ? 'cc-badge-ok' : 'cc-badge-muted'
                              }`}
                            >
                              {shop.isAvailable
                                ? t('carbodyshops.available')
                                : t('carbodyshops.noAvailableSlots')}
                            </span>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </div>

            <aside className="cc-shops-dialog-side">
              {activeShop ? (
                <CarbodyshopSlotsPanel
                  caseItem={caseItem}
                  shop={activeShop}
                  readOnly={readOnly}
                  onSelected={handleSelected}
                />
              ) : (
                <div className="cc-shops-dialog-placeholder">
                  <strong>{t('carbodyshops.modalTitle')}</strong>
                  <p className="cc-muted cc-small-text">
                    {t('carbodyshops.selectShopHint')}
                  </p>
                </div>
              )}
            </aside>
          </div>
        )}
      </div>
    </div>,
    document.body,
  );
}

function formatKm(value: number): string {
  return Number.isInteger(value) ? String(value) : value.toFixed(1);
}
