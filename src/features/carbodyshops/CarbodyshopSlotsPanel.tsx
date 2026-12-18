import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage, errorStatus } from '../../shared/api';
import { stageCarbodyshopSelection } from './api';
import { getLocale } from '../../i18n';
import type { AppointmentSlot, CaseItem, EligibleCarbodyshop } from '../../shared/types';

type Props = {
  caseItem: CaseItem;
  shop: EligibleCarbodyshop;
  readOnly: boolean;
  onSelected: (updated: CaseItem) => void;
};

export function CarbodyshopSlotsPanel({
  caseItem,
  shop,
  readOnly,
  onSelected,
}: Props) {
  const { t } = useTranslation();
  const [selectedSlotKey, setSelectedSlotKey] = useState<string | null>(
    caseItem.carbodyshopId === shop.id ? caseItem.appointmentSlotKey : null,
  );
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    setSelectedSlotKey(
      caseItem.carbodyshopId === shop.id ? caseItem.appointmentSlotKey : null,
    );
    setError(null);
  }, [caseItem.appointmentSlotKey, caseItem.carbodyshopId, shop.id]);

  const grouped = useMemo(() => groupSlotsByDay(shop.slots), [shop.slots]);
  const selectedSlot = shop.slots.find((slot) => slot.key === selectedSlotKey) ?? null;
  const canSelect = !readOnly && !saving && selectedSlot?.available === true;

  async function handleSelect() {
    if (!selectedSlot || !selectedSlot.available || saving) {
      return;
    }
    setSaving(true);
    setError(null);
    try {
      const updated = await stageCarbodyshopSelection(caseItem.id, {
        carbodyshopId: shop.id,
        slotKey: selectedSlot.key,
      });
      onSelected(updated);
    } catch (selectError) {
      setError(
        errorStatus(selectError) === 409
          ? t('carbodyshops.errors.slotConflict')
          : errorMessage(selectError),
      );
    } finally {
      setSaving(false);
    }
  }

  return (
    <div className="cc-shop-slots-panel">
      <header className="cc-shop-slots-panel-head">
        <p className="cc-prompt-head">{t('carbodyshops.modalTitle')}</p>
        <h3 id="cc-shop-slots-title">{shop.name}</h3>
        <p className="cc-muted cc-small-text">
          {shop.address} ·{' '}
          <span className="cc-mono">
            {t('carbodyshops.distanceValue', {
              distance: formatKm(shop.distanceKm),
            })}
          </span>{' '}
          ·{' '}
          <span className="cc-mono">
            {t('carbodyshops.durationValue', { minutes: shop.durationMinutes })}
          </span>
        </p>
      </header>

      <div className="cc-shop-slots-panel-body">
        <p className="cc-rail-label">{t('carbodyshops.slotsLabel')}</p>
        {shop.slots.length === 0 ? (
          <p className="cc-muted">{t('carbodyshops.noSlots')}</p>
        ) : (
          <div className="cc-slot-days">
            {grouped.map(([dayKey, slots]) => (
              <section key={dayKey} className="cc-slot-day">
                <h3>{formatDayLabel(dayKey)}</h3>
                <div className="cc-slot-grid">
                  {slots.map((slot) => {
                    const active = slot.key === selectedSlotKey;
                    const disabled = !slot.available || readOnly || saving;
                    return (
                      <button
                        key={slot.key}
                        type="button"
                        className={`cc-slot-button${active ? ' is-active' : ''}${
                          !slot.available ? ' is-unavailable' : ''
                        }`}
                        onClick={() => setSelectedSlotKey(slot.key)}
                        disabled={disabled}
                        title={
                          slot.available
                            ? undefined
                            : slot.unavailableReason === 'Past'
                              ? t('carbodyshops.slotPast')
                              : t('carbodyshops.slotOccupied')
                        }
                      >
                        <span>{formatSlotRange(slot)}</span>
                        {!slot.available ? (
                          <small>
                            {slot.unavailableReason === 'Past'
                              ? t('carbodyshops.slotPast')
                              : t('carbodyshops.slotOccupied')}
                          </small>
                        ) : null}
                      </button>
                    );
                  })}
                </div>
              </section>
            ))}
          </div>
        )}

        {readOnly ? (
          <p className="cc-muted cc-small-text">{t('caseDetail.readOnly')}</p>
        ) : (
          <p className="cc-muted cc-small-text">
            {selectedSlot ? (
              <>
                {t('carbodyshops.selectedSlot')}:{' '}
                <span className="cc-mono">{formatSlotFull(selectedSlot)}</span>
              </>
            ) : (
              t('carbodyshops.selectPrompt')
            )}
          </p>
        )}

        {error ? <div className="cc-alert">{error}</div> : null}
      </div>

      <footer className="cc-shop-slots-panel-foot">
        {readOnly ? null : (
          <button
            type="button"
            className="cc-primary"
            onClick={() => void handleSelect()}
            disabled={!canSelect}
          >
            {saving ? t('carbodyshops.staging') : t('carbodyshops.confirm')}
          </button>
        )}
      </footer>
    </div>
  );
}

function groupSlotsByDay(slots: AppointmentSlot[]): Array<[string, AppointmentSlot[]]> {
  const groups = new Map<string, AppointmentSlot[]>();
  for (const slot of slots) {
    const date = new Date(slot.startUtc);
    const key = `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(
      date.getDate(),
    ).padStart(2, '0')}`;
    const list = groups.get(key) ?? [];
    list.push(slot);
    groups.set(key, list);
  }
  return [...groups.entries()].sort(([a], [b]) => a.localeCompare(b));
}

function formatDayLabel(dayKey: string): string {
  const [year, month, day] = dayKey.split('-').map(Number);
  const date = new Date(year, month - 1, day);
  return new Intl.DateTimeFormat(getLocale(), {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
  }).format(date);
}

function formatSlotRange(slot: AppointmentSlot): string {
  return `${formatTime(slot.startUtc)}–${formatTime(slot.endUtc)}`;
}

function formatSlotFull(slot: AppointmentSlot): string {
  const date = new Date(slot.startUtc);
  const day = new Intl.DateTimeFormat(getLocale(), {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
  }).format(date);
  return `${day}, ${formatSlotRange(slot)}`;
}

function formatTime(iso: string): string {
  return new Intl.DateTimeFormat(getLocale(), {
    hour: '2-digit',
    minute: '2-digit',
  }).format(new Date(iso));
}

function formatKm(value: number): string {
  return Number.isInteger(value) ? String(value) : value.toFixed(1);
}
