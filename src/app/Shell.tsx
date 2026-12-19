import { type FormEvent, type ReactNode, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { listInsurances } from '../features/auth';
import {
  AgendaDrawer,
  callbackUrgency,
  subscribeCallbacks,
  thresholdsFromMe,
} from '../features/agenda';
import {
  ActiveCallBanner,
  CallWaitingBanner,
} from '../features/calls';
import { CallerLookupDialog, PromptCard } from '../features/prompts';
import { LanguageToggle, NoticeLayer } from '../shared/components';
import {
  COCKPIT_AGENDA_SLOT_ID,
  COCKPIT_HISTORY_SLOT_ID,
} from '../shared/hooks/cockpitActions';
import {
  DEFAULT_CALLBACK_REFRESH_SECONDS,
  DEFAULT_REMINDER_MINUTES,
  ENDED_CALL_KEYS_LIMIT,
  MIN_REFRESH_SECONDS,
  MS_PER_MINUTE,
} from '../shared/lib/constants';
import { callbackHint, formatTime } from '../shared/lib/labels';
import { useEngineStore } from '../shared/store';
import type { CaseItem, Insurance } from '../shared/types';
import { readBooleanPreference, writePreference } from './preferences';
import { navigate, useRoute } from './routing';

type Props = {
  children: ReactNode;
};

const NAV_COLLAPSED_KEY = 'workspaceNavCollapsed';
const LEGACY_NAV_COLLAPSED_KEY = 'cc.workspaceNavCollapsed';
const COCKPIT_COLLAPSED_KEY = 'cockpitCollapsed';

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
  const [navCollapsed, setNavCollapsed] = useState(() =>
    readBooleanPreference(NAV_COLLAPSED_KEY, false, LEGACY_NAV_COLLAPSED_KEY),
  );
  const [cockpitCollapsed, setCockpitCollapsed] = useState(() =>
    readBooleanPreference(COCKPIT_COLLAPSED_KEY, false),
  );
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
  const hasMe = me !== null;
  const reminderLeadMinutes = me?.callbackReminderMinutes ?? DEFAULT_REMINDER_MINUTES;
  const reminderToastLeadMinutes = Math.min(reminderLeadMinutes, thresholds.warningMinutes);

  const incomingKey = incomingCall
    ? (incomingCall.interactionId ??
      (incomingCall.recordId !== null
        ? `record:${incomingCall.recordId}`
        : `${incomingCall.phone}:${incomingCall.atUtc}`))
    : null;

  useEffect(() => {
    writePreference(NAV_COLLAPSED_KEY, navCollapsed);
  }, [navCollapsed]);

  useEffect(() => {
    writePreference(COCKPIT_COLLAPSED_KEY, cockpitCollapsed);
  }, [cockpitCollapsed]);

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
    if (!hasMe) {
      return;
    }

    // Depend on primitive settings, not the `me` object: a realtime `hello`
    // sends a fresh object with identical values and must not resubscribe
    // callbacks (which would fire an immediate duplicate fetch).
    return subscribeCallbacks((items) => {
      const now = Date.now();
      const due = items
        .filter((item) => {
          if (item.callbackAtUtc === null) {
            return false;
          }
          const at = new Date(item.callbackAtUtc).getTime();
          // Upcoming within the configured lead time, or overdue. It stays
          // until the operator dismisses it for the session or the case is
          // closed/resolved.
          return at <= now + reminderToastLeadMinutes * MS_PER_MINUTE;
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

      setReminder((current) => {
        const next = due ?? null;
        if (current === next) {
          return current;
        }
        if (
          current &&
          next &&
          current.id === next.id &&
          current.lastName === next.lastName &&
          current.firstName === next.firstName &&
          current.callbackAtUtc === next.callbackAtUtc &&
          current.callbackKind === next.callbackKind &&
          current.callbackNote === next.callbackNote
        ) {
          return current;
        }
        return next;
      });
    }, reminderRefreshMs);
  }, [hasMe, reminderRefreshMs, reminderToastLeadMinutes]);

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
  const telephonyTone = telephony?.connected ? 'is-ok' : telephony?.enabled ? 'is-danger' : 'is-muted';
  const socketLabel =
    socketStatus === 'open'
      ? t('shell.dock.connected')
      : socketStatus === 'connecting'
        ? t('shell.dock.reconnecting')
        : t('shell.dock.disconnected');
  const socketTone = socketStatus === 'open' ? 'is-ok' : socketStatus === 'connecting' ? 'is-warn' : 'is-danger';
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
                className="cc-input-mono"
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

      <div
        className={`cc-cockpit${navCollapsed ? ' is-nav-collapsed' : ''}${
          cockpitCollapsed ? ' is-cockpit-collapsed' : ''
        }`}
      >
        <aside
          className={`cc-dock cc-dock-left${navCollapsed ? ' is-collapsed' : ''}`}
          aria-label={t('shell.dock.workspace')}
        >
          <div className="cc-dock-head">
            <div className="cc-dock-heading">{t('shell.dock.workspace')}</div>
            <button
              type="button"
              className="cc-dock-toggle"
              aria-expanded={!navCollapsed}
              aria-controls="cc-workspace-nav"
              aria-label={
                navCollapsed ? t('shell.dock.expandNav') : t('shell.dock.collapseNav')
              }
              title={navCollapsed ? t('shell.dock.expandNav') : t('shell.dock.collapseNav')}
              onClick={() => setNavCollapsed((current) => !current)}
            >
              <CollapseNavIcon collapsed={navCollapsed} />
            </button>
          </div>
          <nav
            id="cc-workspace-nav"
            className="cc-dock-nav"
            aria-label={t('shell.dock.workspace')}
          >
            <a
              className={route.name === 'cases' || route.name === 'case' ? 'is-active' : ''}
              aria-current={route.name === 'cases' || route.name === 'case' ? 'page' : undefined}
              aria-label={t('nav.queue')}
              title={t('nav.queue')}
              href="#/"
            >
              <span className="cc-dock-nav-icon" aria-hidden="true"><QueueIcon /></span>
              <span className="cc-dock-nav-label">{t('nav.queue')}</span>
            </a>
            <a
              className={route.name === 'calls' ? 'is-active' : ''}
              aria-current={route.name === 'calls' ? 'page' : undefined}
              aria-label={t('nav.calls')}
              title={t('nav.calls')}
              href="#/calls"
            >
              <span className="cc-dock-nav-icon" aria-hidden="true"><CallsIcon /></span>
              <span className="cc-dock-nav-label">{t('nav.calls')}</span>
            </a>
            <a
              className={route.name === 'settings' ? 'is-active' : ''}
              aria-current={route.name === 'settings' ? 'page' : undefined}
              aria-label={t('nav.settings')}
              title={t('nav.settings')}
              href="#/settings"
            >
              <span className="cc-dock-nav-icon" aria-hidden="true"><SettingsIcon /></span>
              <span className="cc-dock-nav-label">{t('nav.settings')}</span>
            </a>
          </nav>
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
                      {routingAlert.phone ? (
                        <>
                          {' '}
                          (<span className="cc-mono">{routingAlert.phone}</span>)
                        </>
                      ) : null}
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

        <aside
          id="cc-cockpit-panel"
          className={`cc-dock cc-dock-right${cockpitCollapsed ? ' is-collapsed' : ''}`}
          aria-label={t('shell.dock.cockpit')}
        >
          <div className="cc-dock-head">
            <div className="cc-dock-heading">{t('shell.dock.cockpit')}</div>
            <button
              type="button"
              className="cc-dock-toggle"
              aria-expanded={!cockpitCollapsed}
              aria-controls="cc-cockpit-content"
              aria-label={
                cockpitCollapsed
                  ? t('shell.dock.expandCockpit')
                  : t('shell.dock.collapseCockpit')
              }
              title={
                cockpitCollapsed
                  ? t('shell.dock.expandCockpit')
                  : t('shell.dock.collapseCockpit')
              }
              onClick={() => setCockpitCollapsed((current) => !current)}
            >
              <CollapseNavIcon collapsed={!cockpitCollapsed} />
            </button>
          </div>
          <div id="cc-cockpit-content" className="cc-cockpit-content">
            <span id={COCKPIT_AGENDA_SLOT_ID} className="cc-agenda-summary-slot" />

            <section
              className="cc-dock-card cc-dock-operator"
              title={`${me.displayName} · ${
                me.isPaused ? t('shell.dock.paused') : t('shell.dock.available')
              }`}
            >
              <span className="cc-dock-card-icon cc-dock-operator-icon" aria-hidden="true">
                <OperatorIcon />
                <span
                  className={`cc-dock-icon-dot ${me.isPaused ? 'is-warn' : 'is-ok'}`}
                />
              </span>
              <div className="cc-dock-card-body">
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
              </div>
            </section>

            <section
              className={`cc-dock-card cc-dock-active-call${
                activeCall ? '' : ' is-empty'
              }`}
              title={
                activeCall
                  ? `${activeCall.title} · ${activeCall.phone} · ${activeCall.status}`
                  : t('shell.dock.noCall')
              }
            >
              <span
                className={`cc-dock-card-icon cc-dock-call-icon${
                  activeCall?.status === 'Active' ? ' is-live' : ''
                }`}
                aria-hidden="true"
              >
                <PhoneIcon />
                {activeCall ? (
                  <span
                    className={`cc-dock-icon-dot ${
                      activeCall.status === 'Active' ? 'is-ok' : 'is-warn'
                    }`}
                  />
                ) : null}
              </span>
              <div className="cc-dock-card-body">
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
                      <strong className="cc-mono">
                        {activeCall.reference ?? t('common.dash')}
                      </strong>
                    </div>
                  </>
                ) : (
                  <span className="cc-muted cc-small-text">{t('shell.dock.noCall')}</span>
                )}
              </div>
            </section>
          </div>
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
        </div>
        <div className="cc-bottombar-group cc-bottombar-company-group">
          <label className="cc-company-select cc-bottombar-company" title={t('shell.company.active')}>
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
          <span className="cc-bottombar-status cc-bottombar-operator">
            {me.displayName}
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
              <span className="cc-mono">{formatTime(reminder.callbackAtUtc)}</span>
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

function QueueIcon() {
  return (
    <svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" strokeWidth="1.9" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <path d="M8 6h13M8 12h13M8 18h13" />
      <path d="M3 6h.01M3 12h.01M3 18h.01" />
    </svg>
  );
}

function CallsIcon() {
  return (
    <svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" strokeWidth="1.9" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <path d="M22 16.92v3a2 2 0 0 1-2.18 2 19.8 19.8 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6A19.8 19.8 0 0 1 2.12 4.18 2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72c.13.96.36 1.9.69 2.81a2 2 0 0 1-.45 2.11L8.1 9.9a16 16 0 0 0 6 6l1.26-1.25a2 2 0 0 1 2.11-.45c.91.33 1.85.56 2.81.69A2 2 0 0 1 22 16.92Z" />
    </svg>
  );
}

function SettingsIcon() {
  return (
    <svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" strokeWidth="1.9" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <circle cx="12" cy="12" r="3" />
      <path d="M19.4 15a1.7 1.7 0 0 0 .34 1.88l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.7 1.7 0 0 0-1.88-.34 1.7 1.7 0 0 0-1.03 1.56V21a2 2 0 1 1-4 0v-.09A1.7 1.7 0 0 0 8.94 19.4a1.7 1.7 0 0 0-1.88.34l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06A1.7 1.7 0 0 0 4.6 15a1.7 1.7 0 0 0-1.56-1.03H3a2 2 0 1 1 0-4h.09A1.7 1.7 0 0 0 4.6 8.94a1.7 1.7 0 0 0-.34-1.88l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06A1.7 1.7 0 0 0 9 4.6a1.7 1.7 0 0 0 1.03-1.56V3a2 2 0 1 1 4 0v.09A1.7 1.7 0 0 0 15.06 4.6a1.7 1.7 0 0 0 1.88-.34l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06A1.7 1.7 0 0 0 19.4 9c.13.48.5.86 1.03 1.03H21a2 2 0 1 1 0 4h-.09A1.7 1.7 0 0 0 19.4 15Z" />
    </svg>
  );
}

function CollapseNavIcon({ collapsed }: { collapsed: boolean }) {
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
      style={{ transform: collapsed ? 'rotate(180deg)' : undefined }}
    >
      <path d="M15 18l-6-6 6-6" />
    </svg>
  );
}

function OperatorIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="18"
      height="18"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.9"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <circle cx="12" cy="8" r="4" />
      <path d="M4 20c0-3.5 3.6-6 8-6s8 2.5 8 6" />
    </svg>
  );
}

function PhoneIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="18"
      height="18"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.9"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M22 16.92v3a2 2 0 0 1-2.18 2 19.8 19.8 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6A19.8 19.8 0 0 1 2.12 4.18 2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72c.13.96.36 1.9.69 2.81a2 2 0 0 1-.45 2.11L8.1 9.9a16 16 0 0 0 6 6l1.26-1.25a2 2 0 0 1 2.11-.45c.91.33 1.85.56 2.81.69A2 2 0 0 1 22 16.92Z" />
    </svg>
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
