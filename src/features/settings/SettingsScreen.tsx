import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { getLocale } from '../../i18n';
import { errorMessage } from '../../shared/api';
import { getSettings, updateSettings } from './api';
import type { AppSettings, UpdateSettingsPayload } from './api';
import { currentHourInTimeZone } from '../../shared/lib/callWindow';
import { MAX_PHONE_LENGTH, SETTINGS_LIMITS } from '../../shared/lib/constants';
import { formatDateTime } from '../../shared/lib/labels';
import {
  readBooleanPreference,
  readStringPreference,
  writePreference,
} from '../../shared/lib/preferences';
import { CarbodyshopsSettingsSection } from '../carbodyshops';
import { QueueSettingsSection } from './QueueSettingsSection';
import { useEngineStore } from '../../shared/store';

const HOURS = Array.from({ length: SETTINGS_LIMITS.hoursInDay + 1 }, (_, hour) => hour);
const TIME_ZONES = [
  'Europe/Rome',
  'Europe/London',
  'Europe/Paris',
  'Europe/Berlin',
  'Europe/Madrid',
  'UTC',
];

type SettingsTab =
  | 'operations'
  | 'lists'
  | 'telephony'
  | 'companies'
  | 'carbodyshops';
const SETTINGS_TABS: SettingsTab[] = [
  'operations',
  'lists',
  'telephony',
  'companies',
  'carbodyshops',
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
  const [activeTab, setActiveTab] = useState<SettingsTab>(() =>
    readStringPreference('settingsTab', SETTINGS_TABS, 'operations'),
  );
  const [animationsEnabled, setAnimationsEnabled] = useState(() =>
    readBooleanPreference('animations', true),
  );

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
    if (
      settings.defaultMaxAttempts < SETTINGS_LIMITS.maxAttemptsMin ||
      settings.defaultMaxAttempts > SETTINGS_LIMITS.maxAttemptsMax
    ) {
      setError(t('settings.validation.attempts'));
      return;
    }
    if (
      settings.wrapUpSeconds < SETTINGS_LIMITS.wrapUpSecondsMin ||
      settings.wrapUpSeconds > SETTINGS_LIMITS.wrapUpSecondsMax
    ) {
      setError(t('settings.validation.wrapUpSeconds'));
      return;
    }
    if (
      settings.callbackReminderMinutes < SETTINGS_LIMITS.reminderMinutesMin ||
      settings.callbackReminderMinutes > SETTINGS_LIMITS.reminderMinutesMax
    ) {
      setError(t('settings.validation.reminder'));
      return;
    }
    if (
      settings.callbackWarningMinutes < SETTINGS_LIMITS.thresholdMinutesMin ||
      settings.callbackWarningMinutes > SETTINGS_LIMITS.thresholdMinutesMax
    ) {
      setError(t('settings.validation.warningMinutes'));
      return;
    }
    if (
      settings.callbackUrgentMinutes < SETTINGS_LIMITS.thresholdMinutesMin ||
      settings.callbackUrgentMinutes > SETTINGS_LIMITS.thresholdMinutesMax
    ) {
      setError(t('settings.validation.urgentMinutes'));
      return;
    }
    if (settings.callbackUrgentMinutes > settings.callbackWarningMinutes) {
      setError(t('settings.validation.urgentBeforeWarning'));
      return;
    }
    if (
      settings.callbackBannerRefreshSeconds < SETTINGS_LIMITS.refreshSecondsMin ||
      settings.callbackBannerRefreshSeconds > SETTINGS_LIMITS.refreshSecondsMax ||
      settings.callbackReminderRefreshSeconds < SETTINGS_LIMITS.refreshSecondsMin ||
      settings.callbackReminderRefreshSeconds > SETTINGS_LIMITS.refreshSecondsMax ||
      settings.agendaRefreshSeconds < SETTINGS_LIMITS.refreshSecondsMin ||
      settings.agendaRefreshSeconds > SETTINGS_LIMITS.refreshSecondsMax
    ) {
      setError(t('settings.validation.refreshSeconds'));
      return;
    }
    if (
      settings.callbackListHorizonHours < SETTINGS_LIMITS.horizonHoursMin ||
      settings.callbackListHorizonHours > SETTINGS_LIMITS.horizonHoursMax ||
      settings.callbackListLimit < SETTINGS_LIMITS.callbackListLimitMin ||
      settings.callbackListLimit > SETTINGS_LIMITS.callbackListLimitMax ||
      settings.listPageSize < SETTINGS_LIMITS.pageSizeMin ||
      settings.listPageSize > SETTINGS_LIMITS.pageSizeMax ||
      settings.listMaxPageSize < SETTINGS_LIMITS.pageSizeMin ||
      settings.listMaxPageSize > SETTINGS_LIMITS.pageSizeMax ||
      settings.listPageSize > settings.listMaxPageSize ||
      settings.caseSearchMinChars < SETTINGS_LIMITS.searchMinCharsMin ||
      settings.caseSearchMinChars > SETTINGS_LIMITS.searchMinCharsMax ||
      settings.caseSearchLimit < SETTINGS_LIMITS.searchLimitMin ||
      settings.caseSearchLimit > SETTINGS_LIMITS.searchLimitMax ||
      settings.caseNotesLimit < SETTINGS_LIMITS.notesLimitMin ||
      settings.caseNotesLimit > SETTINGS_LIMITS.notesLimitMax
    ) {
      setError(t('settings.validation.lists'));
      return;
    }
    if (
      settings.workshopMaxDistanceKm < SETTINGS_LIMITS.workshopMaxDistanceKmMin ||
      settings.workshopMaxDistanceKm > SETTINGS_LIMITS.workshopMaxDistanceKmMax
    ) {
      setError(t('settings.validation.workshopMaxDistance'));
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
      wrapUpSeconds: settings.wrapUpSeconds,
      callbackReminderMinutes: settings.callbackReminderMinutes,
      callbackWarningMinutes: settings.callbackWarningMinutes,
      callbackUrgentMinutes: settings.callbackUrgentMinutes,
      callbackBannerRefreshSeconds: settings.callbackBannerRefreshSeconds,
      callbackReminderRefreshSeconds: settings.callbackReminderRefreshSeconds,
      agendaRefreshSeconds: settings.agendaRefreshSeconds,
      callbackListHorizonHours: settings.callbackListHorizonHours,
      callbackListLimit: settings.callbackListLimit,
      listPageSize: settings.listPageSize,
      listMaxPageSize: settings.listMaxPageSize,
      caseSearchMinChars: settings.caseSearchMinChars,
      caseSearchLimit: settings.caseSearchLimit,
      caseNotesLimit: settings.caseNotesLimit,
      workshopMaxDistanceKm: settings.workshopMaxDistanceKm,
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

      <div
        className="cc-settings-tabs"
        role="tablist"
        aria-label={t('settings.tabs.label')}
      >
        {SETTINGS_TABS.map((tab) => (
          <button
            key={tab}
            type="button"
            role="tab"
            id={`cc-settings-tab-${tab}`}
            className={`cc-settings-tab${activeTab === tab ? ' is-active' : ''}`}
            aria-selected={activeTab === tab}
            aria-controls="cc-settings-panel"
            onClick={() => {
              setActiveTab(tab);
              writePreference('settingsTab', tab);
            }}
          >
            {t(`settings.tabs.${tab}`)}
          </button>
        ))}
      </div>

      <div className="cc-settings">
        <div
          className="cc-settings-panel"
          role="tabpanel"
          id="cc-settings-panel"
          aria-labelledby={`cc-settings-tab-${activeTab}`}
        >
          {activeTab === 'operations' ? (
            <>
        <section className="cc-card cc-settings-card">
          <h2>{t('settings.appearance.title')}</h2>
          <label className="cc-settings-switch">
            <input
              type="checkbox"
              checked={animationsEnabled}
              onChange={(event) => {
                const enabled = event.target.checked;
                setAnimationsEnabled(enabled);
                writePreference('animations', enabled);
                document.documentElement.dataset.animations = enabled ? 'on' : 'off';
              }}
            />
            {t('settings.appearance.animations')}
          </label>
          <p className="cc-muted cc-small-text">{t('settings.appearance.hint')}</p>
        </section>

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
                min={SETTINGS_LIMITS.maxAttemptsMin}
                max={SETTINGS_LIMITS.maxAttemptsMax}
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
                min={SETTINGS_LIMITS.reminderMinutesMin}
                max={SETTINGS_LIMITS.reminderMinutesMax}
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
          <h2>{t('settings.wrapUp.title')}</h2>
          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>{t('settings.wrapUp.seconds')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.wrapUpSecondsMin}
                max={SETTINGS_LIMITS.wrapUpSecondsMax}
                value={settings.wrapUpSeconds}
                onChange={(event) =>
                  patch({ wrapUpSeconds: Number(event.target.value) })
                }
              />
            </label>
          </div>
          <p className="cc-muted cc-small-text">{t('settings.wrapUp.hint')}</p>
        </section>

        <section className="cc-card cc-settings-card">
          <h2>{t('settings.workshops.title')}</h2>
          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>{t('settings.workshops.maxDistance')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.workshopMaxDistanceKmMin}
                max={SETTINGS_LIMITS.workshopMaxDistanceKmMax}
                value={settings.workshopMaxDistanceKm}
                onChange={(event) =>
                  patch({ workshopMaxDistanceKm: Number(event.target.value) })
                }
              />
            </label>
          </div>
          <p className="cc-muted cc-small-text">{t('settings.workshops.hint')}</p>
        </section>

        <section className="cc-card cc-settings-card">
          <h2>{t('settings.callbackColors.title')}</h2>
          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>{t('settings.callbackColors.warning')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.thresholdMinutesMin}
                max={SETTINGS_LIMITS.thresholdMinutesMax}
                value={settings.callbackWarningMinutes}
                onChange={(event) =>
                  patch({ callbackWarningMinutes: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.callbackColors.urgent')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.thresholdMinutesMin}
                max={SETTINGS_LIMITS.thresholdMinutesMax}
                value={settings.callbackUrgentMinutes}
                onChange={(event) =>
                  patch({ callbackUrgentMinutes: Number(event.target.value) })
                }
              />
            </label>
          </div>
          <p className="cc-muted cc-small-text">{t('settings.callbackColors.hint')}</p>
        </section>
            </>
          ) : null}

          {activeTab === 'lists' ? (
            <>
        <section className="cc-card cc-settings-card">
          <h2>{t('settings.refresh.title')}</h2>
          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>{t('settings.refresh.banners')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.refreshSecondsMin}
                max={SETTINGS_LIMITS.refreshSecondsMax}
                value={settings.callbackBannerRefreshSeconds}
                onChange={(event) =>
                  patch({ callbackBannerRefreshSeconds: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.refresh.reminder')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.refreshSecondsMin}
                max={SETTINGS_LIMITS.refreshSecondsMax}
                value={settings.callbackReminderRefreshSeconds}
                onChange={(event) =>
                  patch({ callbackReminderRefreshSeconds: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.refresh.agenda')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.refreshSecondsMin}
                max={SETTINGS_LIMITS.refreshSecondsMax}
                value={settings.agendaRefreshSeconds}
                onChange={(event) =>
                  patch({ agendaRefreshSeconds: Number(event.target.value) })
                }
              />
            </label>
          </div>
          <p className="cc-muted cc-small-text">{t('settings.refresh.hint')}</p>
        </section>

        <section className="cc-card cc-settings-card">
          <h2>{t('settings.lists.title')}</h2>
          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>{t('settings.lists.callbackHorizon')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.horizonHoursMin}
                max={SETTINGS_LIMITS.horizonHoursMax}
                value={settings.callbackListHorizonHours}
                onChange={(event) =>
                  patch({ callbackListHorizonHours: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.lists.callbackLimit')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.callbackListLimitMin}
                max={SETTINGS_LIMITS.callbackListLimitMax}
                value={settings.callbackListLimit}
                onChange={(event) =>
                  patch({ callbackListLimit: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.lists.pageSize')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.pageSizeMin}
                max={SETTINGS_LIMITS.pageSizeMax}
                value={settings.listPageSize}
                onChange={(event) =>
                  patch({ listPageSize: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.lists.maxPageSize')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.pageSizeMin}
                max={SETTINGS_LIMITS.pageSizeMax}
                value={settings.listMaxPageSize}
                onChange={(event) =>
                  patch({ listMaxPageSize: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.lists.searchMinChars')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.searchMinCharsMin}
                max={SETTINGS_LIMITS.searchMinCharsMax}
                value={settings.caseSearchMinChars}
                onChange={(event) =>
                  patch({ caseSearchMinChars: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.lists.searchLimit')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.searchLimitMin}
                max={SETTINGS_LIMITS.searchLimitMax}
                value={settings.caseSearchLimit}
                onChange={(event) =>
                  patch({ caseSearchLimit: Number(event.target.value) })
                }
              />
            </label>

            <label className="cc-field">
              <span>{t('settings.lists.notesLimit')}</span>
              <input
                type="number"
                min={SETTINGS_LIMITS.notesLimitMin}
                max={SETTINGS_LIMITS.notesLimitMax}
                value={settings.caseNotesLimit}
                onChange={(event) =>
                  patch({ caseNotesLimit: Number(event.target.value) })
                }
              />
            </label>
          </div>
          <p className="cc-muted cc-small-text">{t('settings.lists.hint')}</p>
        </section>
            </>
          ) : null}

          {activeTab === 'companies' ? (
            <>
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
                      className="cc-input-mono"
                      value={insurance.contactPhone ?? ''}
                      onChange={(event) => patchPhone(insurance.id, event.target.value)}
                      placeholder={t('settings.insurances.phonePlaceholder')}
                      maxLength={MAX_PHONE_LENGTH}
                    />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
            </>
          ) : null}

          {activeTab === 'carbodyshops' ? (
            <CarbodyshopsSettingsSection insurances={settings.insurances} />
          ) : null}

          {activeTab === 'telephony' ? (
            <>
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

        <QueueSettingsSection />
            </>
          ) : null}
        </div>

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
