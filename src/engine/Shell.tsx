import { type FormEvent, type ReactNode, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ActiveCallBanner } from './ActiveCallBanner';
import { AgendaDrawer } from './AgendaDrawer';
import { CallWaitingBanner } from './CallWaitingBanner';
import { listCallbacks, listInsurances } from './api';
import { CallerLookupDialog } from './CallerLookupDialog';
import {
  COCKPIT_AGENDA_SLOT_ID,
  COCKPIT_HISTORY_SLOT_ID,
} from './cockpitActions';
import { LanguageToggle } from './LanguageToggle';
import { NoticeLayer } from './NoticeLayer';
import { PromptCard } from './PromptCard';
import { callbackUrgency, thresholdsFromMe } from './callbackUrgency';
import {
  DEFAULT_CALLBACK_REFRESH_SECONDS,
  DEFAULT_REMINDER_MINUTES,
  ENDED_CALL_KEYS_LIMIT,
  MIN_REFRESH_SECONDS,
  MS_PER_MINUTE,
} from './constants';
import { callbackHint, formatTime } from './labels';
import { navigate, useRoute } from './routing';
import { useEngineStore } from './store';
import type { CaseItem, Insurance } from './types';

type Props = {
  children: ReactNode;
};

export function Shell({ children }: Props) {
  const { t } = useTranslation();
  const me = useEngineStore((s) => s.me);
  const telephony = useEngineStore((s) => s.telephony);
  const socketStatus = useEngineStore((s) => s.socketStatus);
  const error = useEngineStore((s) => s.error);
  const routingAlert = useEngineStore((s) => s.routingAlert);
  const incomingCall = useEngineStore((s) => s.incomingCall);
  const callWaiting = useEngineStore((s) => s.callWaiting);
  const prompt = useEngineStore((s) => s.prompt);
  const outboundCall = useEngineStore((s) => s.outboundCall);
  const pendingWrapUp = useEngineStore((s) => s.pendingWrapUp);
  const theme = useEngineStore((s) => s.theme);
  const toggleTheme = useEngineStore((s) => s.toggleTheme);
  const clearError = useEngineStore((s) => s.clearError);
  const dismissAlert = useEngineStore((s) => s.dismissAlert);
  const dismissCallWaiting = useEngineStore((s) => s.dismissCallWaiting);
  const changeCompany = useEngineStore((s) => s.changeCompany);
  const changeExtension = useEngineStore((s) => s.changeExtension);
  const setPaused = useEngineStore((s) => s.setPaused);
  const signOut = useEngineStore((s) => s.signOut);
  const route = useRoute();

  const [editingExtension, setEditingExtension] = useState(false);
  const [extensionDraft, setExtensionDraft] = useState(me?.extension ?? '');
  const [insurances, setInsurances] = useState<Insurance[]>([]);
  const [reminder, setReminder] = useState<CaseItem | null>(null);
  const [lookupOpen, setLookupOpen] = useState(false);
  const [lookupDismissedKey, setLookupDismissedKey] = useState<string | null>(null);
  const dismissedReminders = useRef<Set<string>>(new Set());
  const autoOpenedCall = useRef<string | null>(null);
  const reminderRefreshMs =
    Math.max(
      MIN_REFRESH_SECONDS,
      me?.callbackReminderRefreshSeconds ?? DEFAULT_CALLBACK_REFRESH_SECONDS,
    ) * 1000;
  const thresholds = thresholdsFromMe(me);

  const incomingKey = incomingCall
    ? (incomingCall.interactionId ??
      (incomingCall.recordId !== null
        ? `record:${incomingCall.recordId}`
        : `${incomingCall.phone}:${incomingCall.atUtc}`))
    : null;

  useEffect(() => {
    let active = true;
    listInsurances()
      .then((items) => {
        if (active) {
          setInsurances(items);
        }
      })
      .catch(() => {
        // The current company remains selectable from the local profile.
      });
    return () => {
      active = false;
    };
  }, []);

  // A1/A12: callbacks due within five minutes (or overdue) pop up above any screen.
  useEffect(() => {
    if (!me) {
      return;
    }

    let active = true;
    const check = () => {
      listCallbacks()
        .then((items) => {
          if (!active) {
            return;
          }

          const now = Date.now();
          const leadMinutes = me.callbackReminderMinutes ?? DEFAULT_REMINDER_MINUTES;
          // The reminder can narrow the warning window but never open it earlier
          // than the orange threshold, so the toast never appears green.
          const toastLeadMinutes = Math.min(leadMinutes, thresholds.warningMinutes);
          const due = items
            .filter((item) => {
              if (item.callbackAtUtc === null) {
                return false;
              }
              const at = new Date(item.callbackAtUtc).getTime();
              // Upcoming within the configured lead time, or overdue. It stays
              // until the operator dismisses it for the session or the case is
              // closed/resolved.
              return at <= now + toastLeadMinutes * MS_PER_MINUTE;
            })
            // A dismissed reminder must not block other callbacks later in the
            // same session.
            .filter(
              (item) =>
                !dismissedReminders.current.has(`${item.id}:${item.callbackAtUtc}`),
            )
            .sort(
              (a, b) =>
                new Date(a.callbackAtUtc!).getTime() - new Date(b.callbackAtUtc!).getTime(),
            )[0];

          setReminder(due ?? null);
        })
        .catch(() => {
          // The reminder is an enhancement; never block the workspace.
        });
    };

    check();
    const timer = window.setInterval(check, reminderRefreshMs);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, [me, reminderRefreshMs]);

  // Unknown caller (16): open the plate/surname lookup automatically, unless a
  // PBX prompt is already asking the operator to choose a case.
  useEffect(() => {
    if (!incomingCall) {
      setLookupOpen(false);
      return;
    }
    if (incomingCall.caseId !== null || prompt) {
      setLookupOpen(false);
      return;
    }
    if (lookupDismissedKey === incomingKey) {
      return;
    }
    setLookupOpen(true);
  }, [incomingCall, incomingKey, lookupDismissedKey, prompt]);

  // When a call ends, go to its case; CaseDetail opens the wrap-up dialog.
  useEffect(() => {
    if (!pendingWrapUp) {
      return;
    }
    if (route.name === 'case' && route.id === pendingWrapUp.caseId) {
      return;
    }
    navigate({ name: 'case', id: pendingWrapUp.caseId });
  }, [pendingWrapUp, route]);

  // A matching case is attached by the backend as soon as the call is routed,
  // including for queue-delivered calls. Open the case detail here.
  useEffect(() => {
    if (incomingCall === null || incomingCall.caseId === null) {
      return;
    }

    const key =
      incomingCall.interactionId ??
      (incomingCall.recordId !== null
        ? `record:${incomingCall.recordId}`
        : `${incomingCall.phone}:${incomingCall.atUtc}`);

    if (autoOpenedCall.current === key) {
      return;
    }

    autoOpenedCall.current = key;
    navigate({ name: 'case', id: incomingCall.caseId });
  }, [incomingCall]);

  if (!me) {
    return null;
  }

  const busy = incomingCall !== null || outboundCall !== null;
  const currentCaseId = route.name === 'case' ? route.id : null;
  const reminderUrgency = reminder
    ? callbackUrgency(reminder.callbackAtUtc, Date.now(), thresholds)
    : null;

  const telephonyLabel = !telephony
    ? t('shell.telephony.loading')
    : !telephony.enabled
      ? t('shell.telephony.notConfigured')
      : telephony.connected
        ? t('shell.telephony.connected')
        : t('shell.telephony.disconnected');
  const telephonyClass = telephony?.connected ? 'is-on' : telephony?.enabled ? 'is-off' : 'is-idle';
  const telephonyTone = telephony?.connected ? 'is-ok' : telephony?.enabled ? 'is-danger' : 'is-muted';
  const socketLabel =
    socketStatus === 'open'
      ? t('shell.dock.connected')
      : socketStatus === 'connecting'
        ? t('shell.dock.reconnecting')
        : t('shell.dock.disconnected');
  const socketTone = socketStatus === 'open' ? 'is-ok' : socketStatus === 'connecting' ? 'is-warn' : 'is-danger';
  const routeLabel =
    route.name === 'case'
      ? t('shell.dock.caseDetail')
      : route.name === 'calls'
        ? t('nav.calls')
        : route.name === 'settings'
          ? t('nav.settings')
          : t('nav.queue');
  const activeCall = incomingCall
    ? {
        title: incomingCall.callerName || incomingCall.phone,
        phone: incomingCall.phone,
        status: incomingCall.status,
        reference:
          incomingCall.externalRef ??
          (incomingCall.caseId !== null ? `#${incomingCall.caseId}` : null),
      }
    : outboundCall
      ? {
          title:
            [outboundCall.lastName, outboundCall.firstName].filter(Boolean).join(' ') ||
            outboundCall.phone,
          phone: outboundCall.phone,
          status: outboundCall.status,
          reference:
            outboundCall.externalRef ??
            (outboundCall.caseId ? `#${outboundCall.caseId}` : null),
        }
      : null;

  async function handleExtensionSubmit(event: FormEvent) {
    event.preventDefault();
    if (!extensionDraft.trim()) {
      return;
    }
    await changeExtension(extensionDraft.trim());
    setEditingExtension(false);
  }

  async function handleCompanyChange(insuranceCode: string) {
    if (!insuranceCode || insuranceCode === me?.insurance.code) {
      return;
    }
    await changeCompany(insuranceCode);
    navigate({ name: 'cases' });
  }

  return (
    <div className="cc-app">
      <header className="cc-topbar">
        <div className="cc-brand">
          <span className="cc-brand-mark">{t('app.brandMark')}</span>
          <div>
            <strong>{t('app.title')}</strong>
            <small>
              {me.insurance.name} · {me.displayName}
            </small>
          </div>
        </div>

        <div className="cc-session">
          <label className="cc-company-select" title={t('shell.company.active')}>
            <span className="cc-pill">{t('shell.company.label')}</span>
            <select
              aria-label={t('shell.company.active')}
              value={me.insurance.code}
              disabled={busy || insurances.length === 0}
              onChange={(event) => void handleCompanyChange(event.target.value)}
            >
              {(insurances.length > 0 ? insurances : [me.insurance]).map((insurance) => (
                <option key={insurance.code} value={insurance.code}>
                  {insurance.code}
                </option>
              ))}
            </select>
          </label>
          <span
            className={`cc-telephony ${telephonyClass}`}
            title={
              telephony?.lastError ??
              (socketStatus === 'open' ? '' : t('shell.realtimeDisconnected'))
            }
          >
            <span className="cc-dot" />
            {telephonyLabel}
          </span>
          <button
            type="button"
            className={`cc-pause-button${me.isPaused ? ' is-paused' : ''}`}
            aria-pressed={me.isPaused}
            title={
              me.isPaused
                ? t('shell.pause.resumeHint')
                : t('shell.pause.pauseHint')
            }
            onClick={() => void setPaused(!me.isPaused)}
          >
            <span className="cc-dot" aria-hidden="true" />
            {me.isPaused ? t('shell.pause.resume') : t('shell.pause.pause')}
          </button>
          {busy ? (
            <span className="cc-busy-pill" title={t('shell.busy.actionsDisabled')}>
              {t('shell.busy.inCall')}
            </span>
          ) : null}
          <span className="cc-pill">{t('shell.extension.label')}</span>
          {editingExtension ? (
            <form className="cc-inline-form" onSubmit={handleExtensionSubmit}>
              <input
                inputMode="numeric"
                value={extensionDraft}
                onChange={(event) => setExtensionDraft(event.target.value)}
                autoFocus
              />
              <button type="submit">{t('common.save')}</button>
              <button type="button" onClick={() => setEditingExtension(false)}>
                {t('common.cancel')}
              </button>
            </form>
          ) : (
            <>
              <strong className="cc-extension">{me.extension ?? t('common.dash')}</strong>
              <button
                type="button"
                className="cc-link cc-icon-button"
                disabled={busy}
                aria-label={t('shell.extension.change')}
                title={t('shell.extension.change')}
                onClick={() => {
                  setExtensionDraft(me.extension ?? '');
                  setEditingExtension(true);
                }}
              >
                <PencilIcon />
              </button>
            </>
          )}
          <LanguageToggle />
          <button
            type="button"
            className="cc-link cc-icon-button"
            aria-label={theme === 'darcula' ? t('shell.theme.toLight') : t('shell.theme.toDark')}
            title={theme === 'darcula' ? t('shell.theme.toLight') : t('shell.theme.toDark')}
            onClick={toggleTheme}
          >
            {theme === 'darcula' ? <SunIcon /> : <MoonIcon />}
          </button>
          <button
            type="button"
            className="cc-link cc-icon-button"
            aria-label={t('shell.signOut')}
            title={t('shell.signOut')}
            onClick={signOut}
          >
            <SignOutIcon />
          </button>
        </div>
      </header>

      <div className="cc-cockpit">
        <aside className="cc-dock cc-dock-left" aria-label={t('shell.dock.workspace')}>
          <div className="cc-dock-heading">{t('shell.dock.workspace')}</div>
          <nav className="cc-dock-nav" aria-label={t('shell.dock.workspace')}>
            <a
              className={route.name === 'cases' || route.name === 'case' ? 'is-active' : ''}
              aria-current={route.name === 'cases' || route.name === 'case' ? 'page' : undefined}
              href="#/"
            >
              <span className="cc-dock-nav-index" aria-hidden="true">01</span>
              <span>{t('nav.queue')}</span>
            </a>
            <a
              className={route.name === 'calls' ? 'is-active' : ''}
              aria-current={route.name === 'calls' ? 'page' : undefined}
              href="#/calls"
            >
              <span className="cc-dock-nav-index" aria-hidden="true">02</span>
              <span>{t('nav.calls')}</span>
            </a>
            <a
              className={route.name === 'settings' ? 'is-active' : ''}
              aria-current={route.name === 'settings' ? 'page' : undefined}
              href="#/settings"
            >
              <span className="cc-dock-nav-index" aria-hidden="true">03</span>
              <span>{t('nav.settings')}</span>
            </a>
          </nav>
          <div className="cc-dock-card cc-dock-route-card">
            <span className="cc-dock-label">{t('shell.dock.route')}</span>
            <strong>{routeLabel}</strong>
          </div>
        </aside>

        <div className={`cc-dock-center${route.name === 'case' ? ' is-case' : ''}`}>
          <NoticeLayer
            notices={
              <>
                {error ? (
                  <div className="cc-alert" role="alert">
                    <span>{error}</span>
                    <button type="button" className="cc-link" onClick={clearError}>
                      {t('common.close')}
                    </button>
                  </div>
                ) : null}

                {routingAlert ? (
                  <div className="cc-alert cc-alert-warn" role="alert">
                    <span>
                      <strong>{routingAlert.reason}</strong> —{' '}
                      {routingAlert.detail || t('shell.routing.unrouted')}
                      {routingAlert.phone ? ` (${routingAlert.phone})` : ''}
                    </span>
                    <button type="button" className="cc-link" onClick={dismissAlert}>
                      {t('common.close')}
                    </button>
                  </div>
                ) : null}

                <ActiveCallBanner
                  incomingCall={incomingCall}
                  outboundCall={outboundCall}
                  currentCaseId={currentCaseId}
                  onLookup={() => setLookupOpen(true)}
                />

                <CallWaitingBanner notices={callWaiting} onDismiss={dismissCallWaiting} />
              </>
            }
          >
            <main className={`cc-main${route.name === 'case' ? ' cc-main-case' : ''}`}>
              {children}
            </main>
          </NoticeLayer>
        </div>

        <aside className="cc-dock cc-dock-right" aria-label={t('shell.dock.cockpit')}>
          <div className="cc-dock-heading">{t('shell.dock.cockpit')}</div>

          <section className="cc-dock-card">
            <div className="cc-dock-card-head">
              <span className="cc-dock-label">{t('shell.dock.operator')}</span>
              <span className={`cc-dock-status ${me.isPaused ? 'is-warn' : 'is-ok'}`}>
                <span className="cc-dot" aria-hidden="true" />
                {me.isPaused ? t('shell.dock.paused') : t('shell.dock.available')}
              </span>
            </div>
            <div className="cc-dock-row">
              <span>{t('shell.extension.label')}</span>
              <strong>{me.extension ?? t('common.dash')}</strong>
            </div>
            <div className="cc-dock-row">
              <span>{t('shell.dock.status')}</span>
              <span className={`cc-dock-status ${busy ? 'is-warn' : 'is-ok'}`}>
                {busy ? t('shell.dock.inCall') : t('shell.dock.free')}
              </span>
            </div>
          </section>

          <section className="cc-dock-card">
            <span className="cc-dock-label">{t('shell.dock.activeCall')}</span>
            {activeCall ? (
              <>
                <strong className="cc-dock-call-title">{activeCall.title}</strong>
                <span className="cc-dock-call-phone">{activeCall.phone}</span>
                <div className="cc-dock-row">
                  <span>{t('shell.dock.status')}</span>
                  <span className="cc-badge">{activeCall.status}</span>
                </div>
                <div className="cc-dock-row">
                  <span>{t('shell.dock.case')}</span>
                  <strong>{activeCall.reference ?? t('common.dash')}</strong>
                </div>
              </>
            ) : (
              <span className="cc-muted cc-small-text">{t('shell.dock.noCall')}</span>
            )}
          </section>

          <section className="cc-dock-card">
            <span className="cc-dock-label">{t('shell.dock.signals')}</span>
            <div className="cc-dock-row">
              <span>3CX</span>
              <span className={`cc-dock-status ${telephonyTone}`}>
                <span className="cc-dot" aria-hidden="true" />
                {telephonyLabel}
              </span>
            </div>
            <div className="cc-dock-row">
              <span>{t('shell.dock.realtime')}</span>
              <span className={`cc-dock-status ${socketTone}`}>
                <span className="cc-dot" aria-hidden="true" />
                {socketLabel}
              </span>
            </div>
            {callWaiting.length > 0 ? (
              <div className="cc-dock-row">
                <span>{t('shell.dock.waitingNotices')}</span>
                <strong>{callWaiting.length}</strong>
              </div>
            ) : null}
            {pendingWrapUp ? (
              <div className="cc-dock-row">
                <span>{t('shell.dock.wrapUpPending')}</span>
                <span className="cc-badge cc-badge-warn">!</span>
              </div>
            ) : null}
          </section>
        </aside>
      </div>

      <footer className="cc-bottombar" aria-label={t('shell.dock.cockpit')}>
        <div className="cc-bottombar-group">
          <span className={`cc-bottombar-status ${telephonyTone}`}>
            <span className="cc-dot" aria-hidden="true" />
            3CX · {telephonyLabel}
          </span>
          <span className={`cc-bottombar-status ${socketTone}`}>
            <span className="cc-dot" aria-hidden="true" />
            {t('shell.dock.realtime')} · {socketLabel}
          </span>
          <span className={`cc-bottombar-status ${me.isPaused ? 'is-warn' : 'is-ok'}`}>
            {me.isPaused ? t('shell.dock.paused') : t('shell.dock.available')}
          </span>
        </div>
        <div
          className="cc-bottombar-group cc-bottombar-actions"
          role="group"
          aria-label={t('shell.dock.actions')}
        >
          <span id={COCKPIT_HISTORY_SLOT_ID} className="cc-cockpit-action-slot" />
          <span id={COCKPIT_AGENDA_SLOT_ID} className="cc-cockpit-action-slot" />
        </div>
        <div className="cc-bottombar-group">
          <span className="cc-bottombar-status">
            {t('shell.dock.route')} · <strong>{routeLabel}</strong>
          </span>
          <span className="cc-bottombar-status">
            <strong>{me.insurance.code}</strong> · {me.displayName}
          </span>
        </div>
      </footer>

      {lookupOpen && incomingCall ? (
        <CallerLookupDialog
          incomingCall={incomingCall}
          onClose={() => {
            setLookupOpen(false);
            setLookupDismissedKey(incomingKey);
          }}
        />
      ) : null}

      {reminder ? (
        <div
          className={`cc-reminder is-${reminderUrgency ?? 'calm'}`}
          role="status"
        >
          <div className="cc-reminder-main">
            <strong>
              {reminderUrgency === 'overdue' ? '! ' : ''}
              {reminder.callbackKind === 'Agreed'
                ? t('shell.reminder.agreed')
                : t('shell.reminder.mine')}
              {' · '}
              {formatTime(reminder.callbackAtUtc)}
            </strong>
            <span>
              {reminder.lastName} {reminder.firstName} · {callbackHint(reminder.callbackAtUtc)}
            </span>
            {reminder.callbackNote ? (
              <span className="cc-reminder-note">{reminder.callbackNote}</span>
            ) : null}
          </div>
          <div className="cc-reminder-actions">
            <a
              className="cc-primary cc-small"
              href={`#/cases/${reminder.id}`}
              onClick={() => setReminder(null)}
            >
              {t('shell.reminder.open')}
            </a>
            <button
              type="button"
              className="cc-secondary cc-small"
              onClick={() => {
                dismissedReminders.current.add(`${reminder.id}:${reminder.callbackAtUtc}`);
                setReminder(null);
              }}
            >
              {t('shell.reminder.later')}
            </button>
          </div>
        </div>
      ) : null}

      <AgendaDrawer />
      <PromptCard />

    </div>
  );
}

function PencilIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="16"
      height="16"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M12 20h9" />
      <path d="M16.5 3.5a2.121 2.121 0 0 1 3 3L7 19l-4 1 1-4Z" />
    </svg>
  );
}

function SunIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="16"
      height="16"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <circle cx="12" cy="12" r="4" />
      <path d="M12 2v2M12 20v2M4.93 4.93l1.42 1.42M17.66 17.66l1.41 1.41M2 12h2M20 12h2M4.93 19.07l1.42-1.42M17.66 6.34l1.41-1.41" />
    </svg>
  );
}

function MoonIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="16"
      height="16"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79Z" />
    </svg>
  );
}

function SignOutIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="16"
      height="16"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4" />
      <path d="M16 17l5-5-5-5" />
      <path d="M21 12H9" />
    </svg>
  );
}
