import { useEffect, useState } from 'react';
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
      setError("L'ora di fine deve essere successiva all'ora di inizio.");
      return;
    }
    if (settings.defaultMaxAttempts < 1 || settings.defaultMaxAttempts > 20) {
      setError('I tentativi devono essere tra 1 e 20.');
      return;
    }
    if (settings.callbackReminderMinutes < 0 || settings.callbackReminderMinutes > 120) {
      setError('Il promemoria deve essere tra 0 e 120 minuti.');
      return;
    }
    if (!settings.callWindowTimeZone.trim()) {
      setError('Indica un fuso orario IANA, ad esempio Europe/Rome.');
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
    return <p className="cc-muted">Caricamento configurazione…</p>;
  }

  if (!settings) {
    return (
      <div className="cc-card cc-detail-card">
        <p>Impossibile caricare la configurazione.</p>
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
      return new Intl.DateTimeFormat('it-IT', {
        timeZone: settings.callWindowTimeZone,
        hour: '2-digit',
        minute: '2-digit',
      }).format(new Date());
    } catch {
      return new Date().toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' });
    }
  })();

  const telephonyLabel = !telephony
    ? 'Stato sconosciuto'
    : !telephony.enabled
      ? 'Non configurato'
      : telephony.connected
        ? '3CX connesso'
        : '3CX non connesso';

  return (
    <>
      <div className="cc-title-row cc-queue-head">
        <div>
          <h1>Configurazione</h1>
          <p className="cc-muted">
            Impostazioni applicative con effetto immediato. La modifica è aperta a tutti in
            questa PoC; in produzione sarà riservata agli amministratori.
          </p>
        </div>
        <div className="cc-detail-actions">
          <button
            type="button"
            className="cc-primary"
            onClick={() => void handleSave()}
            disabled={saving}
          >
            {saving ? 'Salvataggio…' : 'Salva configurazione'}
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
          <span>Configurazione salvata. Le modifiche sono già attive.</span>
        </div>
      ) : null}

      <div className="cc-settings">
        <section className="cc-card cc-settings-card">
          <h2>Orari di chiamata</h2>
          <label className="cc-settings-switch">
            <input
              type="checkbox"
              checked={settings.callWindowEnabled}
              onChange={(event) => patch({ callWindowEnabled: event.target.checked })}
            />
            Applica il limite agli orari di chiamata
          </label>

          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>Dalle</span>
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
              <span>Alle</span>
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
              <span>Fuso orario</span>
              <input
                list="cc-timezones"
                value={settings.callWindowTimeZone}
                onChange={(event) => patch({ callWindowTimeZone: event.target.value })}
                placeholder="Europe/Rome"
              />
              <datalist id="cc-timezones">
                {TIME_ZONES.map((zone) => (
                  <option key={zone} value={zone} />
                ))}
              </datalist>
            </label>
          </div>

          <p className="cc-muted cc-small-text">
            Fuori dalla finestra il backend rifiuta le chiamate e il pulsante “Chiama
            cliente” resta disattivato con il motivo.
          </p>
          <p className="cc-settings-status">
            <span
              className={
                callsAllowedNow
                  ? 'cc-badge cc-badge-ok'
                  : 'cc-badge cc-badge-warn'
              }
            >
              {callsAllowedNow ? 'Chiamate consentite ora' : 'Chiamate bloccate ora'}
            </span>
            <span className="cc-muted cc-small-text">
              Ora nel fuso {settings.callWindowTimeZone}: {currentTimeLabel}
            </span>
          </p>
        </section>

        <section className="cc-card cc-settings-card">
          <h2>Tentativi e promemoria</h2>
          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>Tentativi massimi (nuove pratiche)</span>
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
              <span>Promemoria ricontatto (minuti prima)</span>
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
          <p className="cc-muted cc-small-text">
            I tentativi massimi valgono per le pratiche create dopo il salvataggio; il
            promemoria vale per il popup globale dei ricontatti.
          </p>
        </section>

        <section className="cc-card cc-settings-card">
          <h2>Compagnie e contatti</h2>
          <p className="cc-muted cc-small-text">
            Il numero è usato dallo script quando il chiamante non viene trovato.
          </p>
          <table className="cc-table cc-settings-table">
            <thead>
              <tr>
                <th>Codice</th>
                <th>Compagnia</th>
                <th>Telefono linea sinistri</th>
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
                      placeholder="800 000 000"
                      maxLength={32}
                    />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>

        <section className="cc-card cc-settings-card">
          <h2>Telefono / 3CX</h2>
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
              AppDn {telephony?.appDn || '—'} · Interno{' '}
              {me?.extension || telephony?.extension || '—'}
            </span>
          </div>
          {telephony?.lastError ? (
            <p className="cc-muted cc-small-text">Ultimo errore: {telephony.lastError}</p>
          ) : null}
          <p className="cc-muted cc-small-text">
            Host, Client ID/Secret, scope e DID restano nelle variabili d’ambiente del
            deployment e richiedono un riavvio: non vengono salvati in questa maschera.
          </p>
        </section>

        <section className="cc-card cc-settings-card cc-settings-meta">
          <p className="cc-muted cc-small-text">
            Ultimo aggiornamento:{' '}
            {settings.updatedAtUtc ? formatDateTime(settings.updatedAtUtc) : '—'}
            {settings.updatedByName ? ` da ${settings.updatedByName}` : ''}. In produzione
            questa pagina sarà protetta da un ruolo amministratore.
          </p>
        </section>
      </div>
    </>
  );
}
