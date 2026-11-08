import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { useStore } from "zustand";
import type { MakeCallResult } from "../api";
import { createDialerStore } from "../dialer/createDialerStore";
import {
  callStateDetail,
  callStateLabel,
  lineLabel,
  lineTone,
  statusLabel,
  statusTone,
} from "../dialer/selectors";
import { DIALER_THEMES, type DialerTheme } from "../theme";
import dialerCss from "../styles/dialer.css?inline";

export interface DialerProps {
  /** Base URL of the backend bridge. Empty/undefined = same origin. */
  apiBaseUrl?: string;
  title?: string;
  subtitle?: string;
  /** Initial theme; can be changed from the UI and persisted. */
  theme?: DialerTheme;
  /** localStorage key used for the recent-numbers list. */
  storageKey?: string;
  /** localStorage key used for the selected theme. */
  themeStorageKey?: string;
  onCallStarted?: (result: MakeCallResult) => void;
  onError?: (message: string) => void;
  onThemeChange?: (theme: DialerTheme) => void;
}

const KEYS = [
  { value: "1", label: "1" },
  { value: "2", label: "2" },
  { value: "3", label: "3" },
  { value: "4", label: "4" },
  { value: "5", label: "5" },
  { value: "6", label: "6" },
  { value: "7", label: "7" },
  { value: "8", label: "8" },
  { value: "9", label: "9" },
  { value: "*", label: "*" },
  { value: "0", label: "0" },
  { value: "#", label: "#" },
] as const;

export default function Dialer(props: DialerProps) {
  // Keep the latest props available to the store without recreating it.
  const propsRef = useRef(props);
  propsRef.current = props;

  const [store] = useState(() =>
    createDialerStore({
      apiBaseUrl: () => propsRef.current.apiBaseUrl,
      storageKey: () => propsRef.current.storageKey,
      onCallStarted: (result) => propsRef.current.onCallStarted?.(result),
      onError: (message) => propsRef.current.onError?.(message),
      theme: () => propsRef.current.theme,
      themeStorageKey: () => propsRef.current.themeStorageKey,
      onThemeChange: (next) => propsRef.current.onThemeChange?.(next),
    }),
  );

  const {
    number,
    phase,
    error,
    lastResult,
    recent,
    pbx,
    pbxOffline,
    callState,
    incomingCall,
    routeTarget,
    diverting,
    divertFeedback,
    hangingUp,
    hangupFeedback,
    theme,
    append,
    backspace,
    clear,
    input,
    selectRecent,
    setRouteTarget,
    startCall,
    hangup,
    divertIncoming,
    chooseTheme,
    syncTheme,
    connect,
  } = useStore(store);

  useEffect(() => connect(), [connect]);

  // A theme explicitly set by the host after mount takes over (and is
  // persisted). The initial prop is read by the store instead.
  const previousTheme = useRef(props.theme);
  useEffect(() => {
    if (props.theme === previousTheme.current) return;
    previousTheme.current = props.theme;
    syncTheme(props.theme);
  }, [props.theme, syncTheme]);

  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === "Enter") {
      event.preventDefault();
      void startCall();
    } else if (event.key === "Escape") {
      event.preventDefault();
      clear();
    }
  };

  const lineActive = Boolean(incomingCall || callState);
  const currentStatusTone = statusTone(pbx, pbxOffline);
  const currentStatusLabel = statusLabel(pbx, pbxOffline);
  const currentLineTone = lineTone(incomingCall, callState);
  const currentLineLabel = lineLabel(incomingCall, callState);

  return (
    <div className="mcs-dialer" data-theme={theme}>
      <style dangerouslySetInnerHTML={{ __html: dialerCss }} />

      <header className="mcs-header">
        <div>
          <h2 className="mcs-title">{props.title?.trim() || "Centralino"}</h2>
          <p className="mcs-subtitle">
            {props.subtitle?.trim() || "Componi un numero e avvia la chiamata"}
          </p>
        </div>
        <div className="mcs-header-actions">
          <span
            className={`mcs-status mcs-status--${currentLineTone}`}
            title="Stato della linea"
          >
            <span className="mcs-status-dot" aria-hidden="true" />
            {currentLineLabel}
          </span>
          <span
            className={`mcs-status mcs-status--${currentStatusTone}`}
            title={pbx?.lastError ?? "Stato del collegamento al PBX"}
          >
            <span className="mcs-status-dot" aria-hidden="true" />
            {currentStatusLabel}
          </span>
          <div className="mcs-theme" role="group" aria-label="Tema">
            {DIALER_THEMES.map((option) => (
              <button
                key={option.value}
                type="button"
                className="mcs-theme-button"
                aria-label={`Tema ${option.label}`}
                aria-pressed={theme === option.value}
                title={`Tema ${option.label}`}
                onClick={() => chooseTheme(option.value)}
              >
                {option.value === "auto" ? (
                  <AutoIcon />
                ) : option.value === "dark" ? (
                  <MoonIcon />
                ) : (
                  <SunIcon />
                )}
              </button>
            ))}
          </div>
        </div>
      </header>

      {incomingCall && (
        <div className="mcs-incoming" role="alert">
          <div className="mcs-incoming-head">
            <span className="mcs-incoming-pulse" aria-hidden="true" />
            <div className="mcs-incoming-info">
              <strong>Chiamata in ingresso</strong>
              <span>
                {incomingCall.callerName ||
                  incomingCall.callerId ||
                  "Numero sconosciuto"}
              </span>
            </div>
          </div>

          <p className="mcs-incoming-did">
            DID <strong>{incomingCall.did || "—"}</strong> · scegli l’interno
          </p>

          <div
            className="mcs-incoming-targets"
            role="group"
            aria-label="Interno di destinazione"
          >
            {incomingCall.targets.map((target) => (
              <button
                key={target}
                type="button"
                className={
                  routeTarget === target
                    ? "mcs-target mcs-target--selected"
                    : "mcs-target"
                }
                aria-pressed={routeTarget === target}
                onClick={() => setRouteTarget(target)}
              >
                {target}
              </button>
            ))}
          </div>

          <button
            type="button"
            className="mcs-divert"
            disabled={diverting || !routeTarget}
            onClick={() => void divertIncoming()}
          >
            {diverting ? "Inoltro…" : `Inoltra a ${routeTarget || "…"}`}
          </button>
        </div>
      )}

      {divertFeedback && (
        <p
          className={
            divertFeedback.error
              ? "mcs-feedback mcs-feedback--error"
              : "mcs-feedback mcs-feedback--success"
          }
          role="status"
        >
          {divertFeedback.message}
        </p>
      )}

      <div className="mcs-display">
        <input
          className="mcs-input"
          type="tel"
          inputMode="tel"
          autoComplete="off"
          autoCapitalize="off"
          spellCheck={false}
          aria-label="Numero da chiamare"
          placeholder="Numero da chiamare"
          value={number}
          onChange={(event) => input(event.currentTarget.value)}
          onKeyDown={onKeyDown}
        />
      </div>

      <div className="mcs-keypad" role="group" aria-label="Tastierino numerico">
        {KEYS.map((key) => (
          <button
            key={key.value}
            type="button"
            className="mcs-key"
            aria-label={
              key.value === "*"
                ? "asterisco"
                : key.value === "#"
                  ? "cancelletto"
                  : key.label
            }
            onClick={() => append(key.value)}
          >
            {key.label}
          </button>
        ))}
      </div>

      <div className="mcs-tools">
        <button
          type="button"
          className="mcs-tool"
          onClick={() => append("+")}
          title="Prefisso internazionale"
        >
          +
        </button>
        <button
          type="button"
          className="mcs-tool"
          onClick={backspace}
          title="Cancella ultima cifra"
        >
          ⌫
        </button>
        <button
          type="button"
          className="mcs-tool"
          onClick={clear}
          title="Cancella tutto"
        >
          C
        </button>
      </div>

      <button
        type="button"
        className="mcs-call"
        disabled={lineActive}
        aria-busy={phase === "calling"}
        onClick={() => void startCall()}
      >
        {phase === "calling" ? (
          <>
            <span className="mcs-spinner" aria-hidden="true" />
            <span>Chiamata in corso…</span>
          </>
        ) : (
          <>
            <svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
              <path d="M6.62 10.79a15.05 15.05 0 0 0 6.59 6.59l2.2-2.2a1 1 0 0 1 1.02-.24c1.12.37 2.33.57 3.57.57a1 1 0 0 1 1 1V20a1 1 0 0 1-1 1C10.61 21 3 13.39 3 4a1 1 0 0 1 1-1h3.5a1 1 0 0 1 1 1c0 1.24.2 2.45.57 3.57a1 1 0 0 1-.25 1.02l-2.2 2.2Z" />
            </svg>
            <span>Chiama</span>
          </>
        )}
      </button>

      {lineActive && (
        <button
          type="button"
          className="mcs-hangup"
          disabled={hangingUp}
          onClick={() => void hangup()}
        >
          <PhoneOffIcon />
          <span>{hangingUp ? "Chiusura…" : "Riaggancia"}</span>
        </button>
      )}

      {error && (
        <p className="mcs-feedback mcs-feedback--error" role="alert">
          {error}
        </p>
      )}

      {hangupFeedback && (
        <p className="mcs-feedback mcs-feedback--error" role="alert">
          {hangupFeedback}
        </p>
      )}

      {!callState && lastResult && (
        <p className="mcs-feedback mcs-feedback--success" role="status">
          Chiamata avviata da <strong>{lastResult.extension}</strong> verso{" "}
          <strong>{lastResult.destination}</strong>. Rispondi sull'app 3CX per
          collegare il numero.
        </p>
      )}

      {callState && (
        <div
          className={`mcs-callstate mcs-callstate--${callState.phase}`}
          role="status"
          aria-live="polite"
        >
          <span className="mcs-callstate-dot" aria-hidden="true" />
          <div className="mcs-callstate-text">
            <strong>{callStateLabel(callState)}</strong>
            <span>{callStateDetail(callState)}</span>
          </div>
        </div>
      )}

      {recent.length > 0 && (
        <div className="mcs-recent">
          <span className="mcs-recent-label">Recenti</span>
          <div className="mcs-recent-list">
            {recent.map((value) => (
              <button
                key={value}
                type="button"
                className="mcs-chip"
                onClick={() => selectRecent(value)}
              >
                {value}
              </button>
            ))}
          </div>
        </div>
      )}

      <p className="mcs-hint">
        La chiamata parte dall'interno{" "}
        <strong>{pbx?.extension ?? "…"}</strong>. Rispondi sull'app 3CX per
        collegare il numero.
      </p>
    </div>
  );
}

function PhoneOffIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M10.68 13.31a16 16 0 0 0 3.41 2.6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.42 19.42 0 0 1-3.33-2.67m-2.67-3.34A19.79 19.79 0 0 1 2.18 4.18 2 2 0 0 1 4 2h3a2 2 0 0 1 2 1.72c.127.96.361 1.903.7 2.81a2 2 0 0 1-.45 2.11L8.09 9.91" />
      <path d="M2 2l20 20" />
    </svg>
  );
}

function SunIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      aria-hidden="true"
    >
      <circle cx="12" cy="12" r="4" />
      <path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M4.93 19.07l1.41-1.41M17.66 6.34l1.41-1.41" />
    </svg>
  );
}

function MoonIcon() {
  return (
    <svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
      <path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79Z" />
    </svg>
  );
}

function AutoIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      aria-hidden="true"
    >
      <circle cx="12" cy="12" r="9" />
      <path d="M12 3a9 9 0 0 1 0 18Z" fill="currentColor" stroke="none" />
    </svg>
  );
}
