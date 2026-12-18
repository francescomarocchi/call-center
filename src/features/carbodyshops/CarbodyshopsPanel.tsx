import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../shared/api';
import { clearCarbodyshopSelection } from './api';
import { getLocale } from '../../i18n';
import { CarbodyshopsDialog } from './CarbodyshopsDialog';
import type { CaseItem } from '../../shared/types';

type Props = {
  caseItem: CaseItem;
  readOnly: boolean;
  onCaseUpdated: (updated: CaseItem) => void;
};

export function CarbodyshopsPanel({ caseItem, readOnly, onCaseUpdated }: Props) {
  const { t } = useTranslation();
  const [dialogOpen, setDialogOpen] = useState(false);
  const [clearing, setClearing] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const hasSelection = Boolean(caseItem.carbodyshopId || caseItem.appointmentStartUtc);

  async function handleClear() {
    if (clearing) {
      return;
    }
    setClearing(true);
    setError(null);
    try {
      const updated = await clearCarbodyshopSelection(caseItem.id);
      onCaseUpdated(updated);
    } catch (clearError) {
      setError(errorMessage(clearError));
    } finally {
      setClearing(false);
    }
  }

  const triggerLabel = hasSelection
    ? readOnly
      ? t('carbodyshops.openMap')
      : t('carbodyshops.changeCarbodyshop')
    : readOnly
      ? t('carbodyshops.openMap')
      : t('carbodyshops.chooseCarbodyshop');

  return (
    <section className="cc-card cc-shops-card cc-shops-compact">
      <div className="cc-shops-head">
        <div>
          <h2>{t('carbodyshops.cardTitle')}</h2>
        </div>
        <button
          type="button"
          className="cc-secondary cc-small"
          onClick={() => setDialogOpen(true)}
        >
          {triggerLabel}
        </button>
      </div>

      {hasSelection ? (
        <div
          className={`cc-selected-shop${caseItem.workshopSelectionStale ? ' is-stale' : ''}`}
        >
          <div>
            <p>
              <strong>{caseItem.workshopName}</strong>
              {caseItem.workshopAddress ? ` · ${caseItem.workshopAddress}` : ''}
            </p>
            <p className="cc-muted cc-small-text">
              {caseItem.workshopDistanceKm !== null ? (
                <span className="cc-mono">
                  {t('carbodyshops.distanceValue', {
                    distance: formatKm(caseItem.workshopDistanceKm),
                  })}
                </span>
              ) : null}
              {caseItem.workshopDurationMinutes !== null ? (
                <>
                  {' · '}
                  <span className="cc-mono">
                    {t('carbodyshops.durationValue', {
                      minutes: caseItem.workshopDurationMinutes,
                    })}
                  </span>
                </>
              ) : null}
              {caseItem.appointmentStartUtc ? (
                <>
                  {' · '}
                  {t('carbodyshops.appointment')}:{' '}
                  <span className="cc-mono">
                    {formatAppointment(
                      caseItem.appointmentStartUtc,
                      caseItem.appointmentEndUtc,
                    )}
                  </span>
                </>
              ) : null}
            </p>
            {caseItem.workshopSelectionStale ? (
              <span className="cc-badge cc-badge-danger">
                {t('carbodyshops.selectionStale')}
              </span>
            ) : null}
          </div>
          {!readOnly ? (
            <button
              type="button"
              className="cc-link cc-small"
              onClick={() => void handleClear()}
              disabled={clearing}
            >
              {t('carbodyshops.clearSelection')}
            </button>
          ) : null}
        </div>
      ) : (
        <p className="cc-muted cc-small-text">
          {readOnly ? t('carbodyshops.noSelection') : t('carbodyshops.chooseShopHint')}
        </p>
      )}

      {error ? <div className="cc-alert">{error}</div> : null}

      {dialogOpen ? (
        <CarbodyshopsDialog
          caseItem={caseItem}
          readOnly={readOnly}
          onClose={() => setDialogOpen(false)}
          onCaseUpdated={onCaseUpdated}
        />
      ) : null}
    </section>
  );
}

function formatKm(value: number): string {
  return Number.isInteger(value) ? String(value) : value.toFixed(1);
}

function formatAppointment(startIso: string, endIso: string | null): string {
  const start = new Date(startIso);
  const day = new Intl.DateTimeFormat(getLocale(), {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
  }).format(start);
  const startTime = new Intl.DateTimeFormat(getLocale(), {
    hour: '2-digit',
    minute: '2-digit',
  }).format(start);
  if (!endIso) {
    return `${day}, ${startTime}`;
  }
  const endTime = new Intl.DateTimeFormat(getLocale(), {
    hour: '2-digit',
    minute: '2-digit',
  }).format(new Date(endIso));
  return `${day}, ${startTime}–${endTime}`;
}
