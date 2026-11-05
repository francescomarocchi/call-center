import { For, Show } from "solid-js";
import type { MakeCallResult } from "../api";
import { createDialerController } from "../dialer/createDialerController";
import { createDialerTheme } from "../dialer/createDialerTheme";
import { callStateDetail, callStateLabel } from "../dialer/selectors";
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
  const {
    number,
    phase,
    error,
    lastResult,
    recent,
    pbx,
    callState,
    incomingCall,
    routeTarget,
    diverting,
    divertFeedback,
    hangingUp,
    hangupFeedback,
    canSubmit,
    lineActive,
    statusTone,
    statusLabel,
    lineTone,
    lineLabel,
    append,
    backspace,
    clear,
    input,
    selectRecent,
    setRouteTarget,
    startCall,
    hangup,
    divertIncoming,
  } = createDialerController({
    apiBaseUrl: () => props.apiBaseUrl,
    storageKey: () => props.storageKey,
    onCallStarted: (result) => props.onCallStarted?.(result),
    onError: (message) => props.onError?.(message),
  });

  const { theme, chooseTheme } = createDialerTheme({
    theme: () => props.theme,
    themeStorageKey: () => props.themeStorageKey,
    onChange: (next) => props.onThemeChange?.(next),
  });

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === "Enter") {
      event.preventDefault();
      void startCall();
    } else if (event.key === "Escape") {
      event.preventDefault();
      clear();
    }
  };

  return (
    <div class="mcs-dialer" data-theme={theme()}>
      <style>{dialerCss}</style>

      <header class="mcs-header">
        <div>
          <h2 class="mcs-title">{props.title?.trim() || "Centralino"}</h2>
          <p class="mcs-subtitle">
            {props.subtitle?.trim() || "Componi un numero e avvia la chiamata"}
          </p>
        </div>
        <div class="mcs-header-actions">
          <span
            class={`mcs-status mcs-status--${lineTone()}`}
            title="Stato della linea"
          >
            <span class="mcs-status-dot" aria-hidden="true" />
            {lineLabel()}
          </span>
          <span
            class={`mcs-status mcs-status--${statusTone()}`}
            title={pbx()?.lastError ?? "Stato del collegamento al PBX"}
          >
            <span class="mcs-status-dot" aria-hidden="true" />
            {statusLabel()}
          </span>
          <div class="mcs-theme" role="group" aria-label="Tema">
            <For each={DIALER_THEMES}>
              {(option) => (
                <button
                  type="button"
                  class="mcs-theme-button"
                  aria-label={`Tema ${option.label}`}
                  aria-pressed={theme() === option.value}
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
              )}
            </For>
          </div>
        </div>
      </header>

      <Show when={incomingCall()}>
        {(call) => (
          <div class="mcs-incoming" role="alert">
            <div class="mcs-incoming-head">
              <span class="mcs-incoming-pulse" aria-hidden="true" />
              <div class="mcs-incoming-info">
                <strong>Chiamata in ingresso</strong>
                <span>
                  {call().callerName || call().callerId || "Numero sconosciuto"}
                </span>
              </div>
            </div>

            <p class="mcs-incoming-did">
              DID <strong>{call().did || "—"}</strong> · scegli l’interno
            </p>

            <div
              class="mcs-incoming-targets"
              role="group"
              aria-label="Interno di destinazione"
            >
              <For each={call().targets}>
                {(target) => (
                  <button
                    type="button"
                    class="mcs-target"
                    classList={{
                      "mcs-target--selected": routeTarget() === target,
                    }}
                    aria-pressed={routeTarget() === target}
                    onClick={() => setRouteTarget(target)}
                  >
                    {target}
                  </button>
                )}
              </For>
            </div>

            <button
              type="button"
              class="mcs-divert"
              disabled={diverting() || !routeTarget()}
              onClick={() => void divertIncoming()}
            >
              {diverting() ? "Inoltro…" : `Inoltra a ${routeTarget() || "…"}`}
            </button>
          </div>
        )}
      </Show>

      <Show when={divertFeedback()}>
        {(feedback) => (
          <p
            class="mcs-feedback"
            classList={{
              "mcs-feedback--error": feedback().error,
              "mcs-feedback--success": !feedback().error,
            }}
            role="status"
          >
            {feedback().message}
          </p>
        )}
      </Show>

      <div class="mcs-display">
        <input
          class="mcs-input"
          type="tel"
          inputmode="tel"
          autocomplete="off"
          autocapitalize="off"
          spellcheck={false}
          aria-label="Numero da chiamare"
          placeholder="Numero da chiamare"
          value={number()}
          onInput={(event) => input(event.currentTarget.value)}
          onKeyDown={onKeyDown}
        />
      </div>

      <div class="mcs-keypad" role="group" aria-label="Tastierino numerico">
        <For each={KEYS}>
          {(key) => (
            <button
              type="button"
              class="mcs-key"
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
          )}
        </For>
      </div>

      <div class="mcs-tools">
        <button
          type="button"
          class="mcs-tool"
          onClick={() => append("+")}
          title="Prefisso internazionale"
        >
          +
        </button>
        <button
          type="button"
          class="mcs-tool"
          onClick={backspace}
          title="Cancella ultima cifra"
        >
          ⌫
        </button>
        <button
          type="button"
          class="mcs-tool"
          onClick={clear}
          title="Cancella tutto"
        >
          C
        </button>
      </div>

      <button
        type="button"
        class="mcs-call"
        disabled={lineActive()}
        aria-busy={phase() === "calling"}
        onClick={() => void startCall()}
      >
        <Show
          when={phase() === "calling"}
          fallback={
            <>
              <svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
                <path d="M6.62 10.79a15.05 15.05 0 0 0 6.59 6.59l2.2-2.2a1 1 0 0 1 1.02-.24c1.12.37 2.33.57 3.57.57a1 1 0 0 1 1 1V20a1 1 0 0 1-1 1C10.61 21 3 13.39 3 4a1 1 0 0 1 1-1h3.5a1 1 0 0 1 1 1c0 1.24.2 2.45.57 3.57a1 1 0 0 1-.25 1.02l-2.2 2.2Z" />
              </svg>
              <span>Chiama</span>
            </>
          }
        >
          <span class="mcs-spinner" aria-hidden="true" />
          <span>Chiamata in corso…</span>
        </Show>
      </button>

      <Show when={lineActive()}>
        <button
          type="button"
          class="mcs-hangup"
          disabled={hangingUp()}
          onClick={() => void hangup()}
        >
          <PhoneOffIcon />
          <span>{hangingUp() ? "Chiusura…" : "Riaggancia"}</span>
        </button>
      </Show>

      <Show when={error()}>
        {(message) => (
          <p class="mcs-feedback mcs-feedback--error" role="alert">
            {message()}
          </p>
        )}
      </Show>

      <Show when={hangupFeedback()}>
        {(message) => (
          <p class="mcs-feedback mcs-feedback--error" role="alert">
            {message()}
          </p>
        )}
      </Show>

      <Show when={callState() ? null : lastResult()}>
        {(result) => (
          <p class="mcs-feedback mcs-feedback--success" role="status">
            Chiamata avviata da <strong>{result().extension}</strong> verso{" "}
            <strong>{result().destination}</strong>. Rispondi sull'app 3CX per
            collegare il numero.
          </p>
        )}
      </Show>

      <Show when={callState()}>
        {(state) => (
          <div
            class={`mcs-callstate mcs-callstate--${state().phase}`}
            role="status"
            aria-live="polite"
          >
            <span class="mcs-callstate-dot" aria-hidden="true" />
            <div class="mcs-callstate-text">
              <strong>{callStateLabel(state())}</strong>
              <span>{callStateDetail(state())}</span>
            </div>
          </div>
        )}
      </Show>

      <Show when={recent().length > 0}>
        <div class="mcs-recent">
          <span class="mcs-recent-label">Recenti</span>
          <div class="mcs-recent-list">
            <For each={recent()}>
              {(value) => (
                <button
                  type="button"
                  class="mcs-chip"
                  onClick={() => selectRecent(value)}
                >
                  {value}
                </button>
              )}
            </For>
          </div>
        </div>
      </Show>

      <p class="mcs-hint">
        La chiamata parte dall'interno{" "}
        <strong>{pbx()?.extension ?? "…"}</strong>. Rispondi sull'app 3CX per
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
      stroke-width="2"
      stroke-linecap="round"
      stroke-linejoin="round"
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
      stroke-width="2"
      stroke-linecap="round"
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
      stroke-width="2"
      aria-hidden="true"
    >
      <circle cx="12" cy="12" r="9" />
      <path d="M12 3a9 9 0 0 1 0 18Z" fill="currentColor" stroke="none" />
    </svg>
  );
}
