import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { getLocale } from '../i18n';
import { errorMessage, getSettings, updateSettings } from './api';
import type { AppSettings, UpdateSettingsPayload } from './api';
import { currentHourInTimeZone } from './callWindow';
import { formatDateTime } from './labels';
import { useEngineStore } from './store';

const HOURS = Array.from({ length: 25 }, (_, hour) => hour);
const TIME_ZONES = [
  'Europe/Rome',
  'Europe/London',
  'Europe/Paris',
  'Europe/Berlin',
  'Europe/Madrid',
  'UTC',
];

export function SettingsScreen() {
  const { t } = useTranslation();
  const me = useEngineStore((s) => s.me);
  const telephony = useEngineStore((s) => s.telephony);
  const refreshMe = useEngineStore((s) => s.refreshMe);

  const [settings, setSettings] = useState<AppSettings | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    let active = true;
    getSettings()
      .then((value) => {
        if (active) {
          setSettings(value);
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
  }, []);

  function patch(partial: Partial<AppSettings>) {
    setSaved(false);
    setSettings((current) => (current ? { ...current, ...partial } : current));
  }

  function patchPhone(id: number, value: string) {
    setSaved(false);
    setSettings((current) =>
      current
        ? {
            ...current,
            insurances: current.insurances.map((item) =>
              item.id === id ? { ...item, contactPhone: value } : item,
            ),
          }
        : current,
    );
  }

  async function handleSave() {
    if (!settings || saving) {
      return;
    }

    if (settings.callWindowStartHour >= settings.callWindowEndHour) {
      setError(t('settings.validation.endHour'));
      return;
    }
    if (settings.defaultMaxAttempts < 1 || settings.defaultMaxAttempts > 20) {
      setError(t('settings.validation.attempts'));
      return;
    }
    if (settings.callbackReminderMinutes < 0 || settings.callbackReminderMinutes > 120) {
      setError(t('settings.validation.reminder'));
      return;
    }
    if (!settings.callWindowTimeZone.trim()) {
      setError(t('settings.validation.timeZone'));
      return;
    }

    setSaving(true);
    setError(null);
    setSaved(false);

    const payload: UpdateSettingsPayload = {
      callWindowEnabled: settings.callWindowEnabled,
      callWindowStartHour: settings.callWindowStartHour,
      callWindowEndHour: settings.callWindowEndHour,
      callWindowTimeZone: settings.callWindowTimeZone.trim(),
      defaultMaxAttempts: settings.defaultMaxAttempts,
      callbackReminderMinutes: settings.callbackReminderMinutes,
      insurances: settings.insurances.map((item) => ({
        id: item.id,
        contactPhone: item.contactPhone?.trim() || null,
      })),
    };

    try {
      const updated = await updateSettings(payload);
      setSettings(updated);
      setSaved(true);
      await refreshMe();
    } catch (saveError) {
      setError(errorMessage(saveError));
    } finally {
      setSaving(false);
    }
  }

  if (loading) {
    return <p className="cc-muted">{t('settings.loading')}</p>;
  }

  if (!settings) {
    return (
      <div className="cc-card cc-detail-card">
        <p>{t('settings.loadError')}</p>
        {error ? <div className="cc-alert">{error}</div> : null}
      </div>
    );
  }

  const currentHour = currentHourInTimeZone(settings.callWindowTimeZone);
  const callsAllowedNow =
    !settings.callWindowEnabled ||
    (currentHour >= settings.callWindowStartHour && currentHour < settings.callWindowEndHour);
  const currentTimeLabel = (() => {
    try {
      return new Intl.DateTimeFormat(getLocale(), {
        timeZone: settings.callWindowTimeZone,
        hour: '2-digit',
        minute: '2-digit',
      }).format(new Date());
    } catch {
      return new Date().toLocaleTimeString(getLocale(), {
        hour: '2-digit',
        minute: '2-digit',
      });
    }
  })();

  const telephonyLabel = !telephony
    ? t('settings.telephony.unknown')
    : !telephony.enabled
      ? t('settings.telephony.notConfigured')
      : telephony.connected
        ? t('settings.telephony.connected')
        : t('settings.telephony.disconnected');

  return (
    <>
      <div className="cc-title-row cc-queue-head">
        <div>
          <h1>{t('settings.title')}</h1>
          <p className="cc-muted">{t('settings.description')}</p>
        </div>
        <div className="cc-detail-actions">
          <button
            type="button"
            className="cc-primary"
            onClick={() => void handleSave()}
            disabled={saving}
          >
            {saving ? t('common.saving') : t('settings.save')}
          </button>
        </div>
      </div>

      {error ? (
        <div className="cc-alert" role="alert">
          <span>{error}</span>
        </div>
      ) : null}
      {saved ? (
        <div className="cc-alert cc-alert-success" role="status">
          <span>{t('settings.saved')}</span>
        </div>
      ) : null}

      <div className="cc-settings">
        <section className="cc-card cc-settings-card">
          <h2>{t('settings.callWindow.title')}</h2>
          <label className="cc-settings-switch">
            <input
              type="checkbox"
              checked={settings.callWindowEnabled}
              onChange={(event) => patch({ callWindowEnabled: event.target.checked })}
            />
            {t('settings.callWindow.enabled')}
          </label>

          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>{t('settings.callWindow.from')}</span>
              <select
                value={settings.callWindowStartHour}
                onChange={(event) =>
                  patch({ callWindowStartHour: Number(event.target.value) })
                }
              >
                {HOURS.map((hour) => (
                  <option key={hour} value={hour}>
                    {String(hour).padStart(2, '0')}:00
                  </option>
                ))}
              </select>
            </label>

            <label className="cc-field">
              <span>{t('settings.callWindow.to')}</span>
              <select
                value={settings.callWindowEndHour}
                onChange={(event) =>
                  patch({ callWindowEndHour: Number(event.target.value) })
                }
              >
                {HOURS.map((hour) => (
                  <option key={hour} value={hour}>
                    {String(hour).padStart(2, '0')}:00
                  </option>
                ))}
              </select>
            </label>

            <label className="cc-field">
              <span>{t('settings.callWindow.timeZone')}</span>
              <input
                list="cc-timezones"
                value={settings.callWindowTimeZone}
                onChange={(event) => patch({ callWindowTimeZone: event.target.value })}
                placeholder={t('settings.callWindow.timeZonePlaceholder')}
              />
              <datalist id="cc-timezones">
                {TIME_ZONES.map((zone) => (
                  <option key={zone} value={zone} />
                ))}
              </datalist>
            </label>
          </div>

          <p className="cc-muted cc-small-text">{t('settings.callWindow.hint')}</p>
          <p className="cc-settings-status">
            <span
              className={
                callsAllowedNow
                  ? 'cc-badge cc-badge-ok'
                  : 'cc-badge cc-badge-warn'
              }
            >
              {callsAllowedNow
                ? t('settings.callWindow.allowed')
                : t('settings.callWindow.blocked')}
            </span>
            <span className="cc-muted cc-small-text">
              {t('settings.callWindow.currentTime', {
                timeZone: settings.callWindowTimeZone,
                time: currentTimeLabel,
              })}
            </span>
          </p>
        </section>

        <section className="cc-card cc-settings-card">
          <h2>{t('settings.retries.title')}</h2>
          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>{t('settings.retries.maxAttempts')}</span>
              <input
                type="number"
                min={1}
                max={20}
                value={settings.defaultMaxAttempts}
                onChange={(event) =>
                  patch({ defaultMaxAttempts: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.retries.reminderMinutes')}</span>
              <input
                type="number"
                min={0}
                max={120}
                value={settings.callbackReminderMinutes}
                onChange={(event) =>
                  patch({ callbackReminderMinutes: Number(event.target.value) })
                }
              />
            </label>
          </div>
          <p className="cc-muted cc-small-text">{t('settings.retries.hint')}</p>
        </section>

        <section className="cc-card cc-settings-card">
          <h2>{t('settings.insurances.title')}</h2>
          <p className="cc-muted cc-small-text">{t('settings.insurances.hint')}</p>
          <table className="cc-table cc-settings-table">
            <thead>
              <tr>
                <th>{t('settings.insurances.code')}</th>
                <th>{t('settings.insurances.company')}</th>
                <th>{t('settings.insurances.phone')}</th>
              </tr>
            </thead>
            <tbody>
              {settings.insurances.map((insurance) => (
                <tr key={insurance.id}>
                  <td>
                    <span className="cc-badge">{insurance.code}</span>
                  </td>
                  <td>{insurance.name}</td>
                  <td>
                    <input
                      value={insurance.contactPhone ?? ''}
                      onChange={(event) => patchPhone(insurance.id, event.target.value)}
                      placeholder={t('settings.insurances.phonePlaceholder')}
                      maxLength={32}
                    />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>

        <section className="cc-card cc-settings-card">
          <h2>{t('settings.telephony.title')}</h2>
          <div className="cc-settings-telephony">
            <span
              className={
                telephony?.connected
                  ? 'cc-badge cc-badge-ok'
                  : telephony?.enabled
                    ? 'cc-badge cc-badge-danger'
                    : 'cc-badge cc-badge-muted'
              }
            >
              {telephonyLabel}
            </span>
            <span className="cc-muted">
              {t('settings.telephony.appDn', {
                appDn: telephony?.appDn || t('common.dash'),
                extension: me?.extension || telephony?.extension || t('common.dash'),
              })}
            </span>
          </div>
          {telephony?.lastError ? (
            <p className="cc-muted cc-small-text">
              {t('settings.telephony.lastError', { error: telephony.lastError })}
            </p>
          ) : null}
          <p className="cc-muted cc-small-text">{t('settings.telephony.hint')}</p>
        </section>

        <section className="cc-card cc-settings-card cc-settings-meta">
          <p className="cc-muted cc-small-text">
            {t('settings.meta.updated', {
              date: settings.updatedAtUtc
                ? formatDateTime(settings.updatedAtUtc)
                : t('settings.meta.never'),
              by: settings.updatedByName
                ? t('settings.meta.by', { name: settings.updatedByName })
                : '',
            })}
          </p>
        </section>
      </div>
    </>
  );
}
