import { createStore } from 'zustand/vanilla';
import {
  divertCall,
  fetchStatus,
  hangupCall,
  makeCall,
  normalizeDestination,
  subscribeCallState,
  subscribeIncomingCalls,
  type CallState,
  type IncomingCall,
  type MakeCallResult,
  type PbxStatus,
} from '../api';
import { isDialerTheme, type DialerTheme } from '../theme';

export type Phase = 'idle' | 'calling' | 'success' | 'error';

export interface DialerFeedback {
  message: string;
  error: boolean;
}

export interface DialerStoreOptions {
  /** Base URL of the backend bridge. Read lazily so it can stay reactive. */
  apiBaseUrl: () => string | undefined;
  /** localStorage key used for the recent-numbers list. */
  storageKey: () => string | undefined;
  onCallStarted?: (result: MakeCallResult) => void;
  onError?: (message: string) => void;
  /** Theme explicitly requested by the host, if any. */
  theme: () => DialerTheme | undefined;
  /** localStorage key used for the selected theme. */
  themeStorageKey?: () => string | undefined;
  onThemeChange?: (theme: DialerTheme) => void;
}

export interface DialerState {
  number: string;
  phase: Phase;
  error: string | null;
  lastResult: MakeCallResult | null;
  recent: string[];
  pbx: PbxStatus | null;
  pbxOffline: boolean;
  callState: CallState | null;
  incomingCall: IncomingCall | null;
  routeTarget: string;
  diverting: boolean;
  divertFeedback: DialerFeedback | null;
  hangingUp: boolean;
  hangupFeedback: string | null;
  theme: DialerTheme;

  append: (key: string) => void;
  backspace: () => void;
  clear: () => void;
  input: (value: string) => void;
  selectRecent: (value: string) => void;
  setRouteTarget: (target: string) => void;
  startCall: () => Promise<void>;
  hangup: () => Promise<void>;
  divertIncoming: () => Promise<void>;
  chooseTheme: (theme: DialerTheme) => void;
  syncTheme: (theme: DialerTheme | undefined) => void;
  /** Opens subscriptions and polling. Returns an idempotent disposer. */
  connect: () => () => void;
}

const DEFAULT_STORAGE_KEY = 'mycarsafe-dialer:recent';
const DEFAULT_THEME_STORAGE_KEY = 'mycarsafe-dialer:theme';
const MAX_RECENT = 5;
const VALID_NUMBER = /^\+?[0-9*#]{1,32}$/;

/**
 * Per-dialer Zustand store. A factory (instead of a module-level singleton)
 * keeps number, phase, recent numbers and theme isolated between embedded
 * dialer instances, while the WebSocket client in `api.ts` stays shared.
 */
export function createDialerStore(options: DialerStoreOptions) {
  let callController: AbortController | null = null;
  let disconnect: (() => void) | null = null;

  const storageKey = () =>
    (options.storageKey() ?? '').trim() || DEFAULT_STORAGE_KEY;

  const themeStorageKey = () =>
    (options.themeStorageKey?.() ?? '').trim() || DEFAULT_THEME_STORAGE_KEY;

  const readInitialTheme = (): DialerTheme => {
    if (typeof localStorage !== 'undefined') {
      try {
        const stored = localStorage.getItem(themeStorageKey());
        if (isDialerTheme(stored)) return stored;
      } catch {
        // Ignore blocked storage; fall back to the prop/system preference.
      }
    }
    const requested = options.theme();
    if (isDialerTheme(requested)) return requested;
    return 'auto';
  };

  const persistTheme = (next: DialerTheme) => {
    if (typeof localStorage === 'undefined') return;
    try {
      localStorage.setItem(themeStorageKey(), next);
    } catch {
      // Storage may be blocked; the theme still applies for this session.
    }
  };

  return createStore<DialerState>()((set, get) => {
    const resetFeedback = () =>
      set({ phase: 'idle', error: null, lastResult: null });

    /** Removes every trace of the outgoing call once it is over. */
    const clearOutgoingCall = () =>
      set({
        callState: null,
        lastResult: null,
        phase: 'idle',
        error: null,
        hangupFeedback: null,
      });

    /** Removes every trace of the incoming call once it is gone. */
    const clearIncomingCall = () =>
      set({
        incomingCall: null,
        diverting: false,
        divertFeedback: null,
        hangupFeedback: null,
      });

    const loadRecent = () => {
      if (typeof localStorage === 'undefined') return;
      try {
        const parsed: unknown = JSON.parse(
          localStorage.getItem(storageKey()) ?? '[]',
        );
        if (!Array.isArray(parsed)) return;
        set({
          recent: parsed
            .filter((item): item is string => typeof item === 'string')
            .slice(0, MAX_RECENT),
        });
      } catch {
        // A corrupt/blocked localStorage must never break the dialer.
      }
    };

    const remember = (value: string) => {
      const next = [value, ...get().recent.filter((item) => item !== value)].slice(
        0,
        MAX_RECENT,
      );
      set({ recent: next });
      if (typeof localStorage === 'undefined') return;
      try {
        localStorage.setItem(storageKey(), JSON.stringify(next));
      } catch {
        // Storage may be full or disabled; the call still works.
      }
    };

    const connect = (): (() => void) => {
      if (disconnect) return disconnect;

      let disposed = false;
      let timer: ReturnType<typeof setTimeout> | undefined;

      loadRecent();

      const unsubscribeCallState = subscribeCallState(
        options.apiBaseUrl(),
        (state) => {
          if (state.phase === 'ended') {
            clearOutgoingCall();
            return;
          }
          set({ callState: state });
        },
      );

      const unsubscribeIncoming = subscribeIncomingCalls(
        options.apiBaseUrl(),
        (event) => {
          if (event.type === 'incoming') {
            const current = get().incomingCall;
            set({ incomingCall: event.call, hangupFeedback: null });

            // The backend re-sends the call when its status changes (Ringing →
            // Connected). Do not reset the operator's target selection then.
            if (current?.participantId !== event.call.participantId) {
              set({
                routeTarget: event.call.targets[0] ?? '',
                divertFeedback: null,
              });
            }
            return;
          }

          if (get().incomingCall?.participantId === event.participantId) {
            clearIncomingCall();
          }
        },
      );

      const poll = async () => {
        try {
          const status = await fetchStatus(options.apiBaseUrl());
          if (disposed) return;
          set({ pbx: status, pbxOffline: false });
        } catch {
          if (disposed) return;
          set({ pbx: null, pbxOffline: true });
        } finally {
          if (!disposed) timer = setTimeout(() => void poll(), 15_000);
        }
      };

      void poll();

      const cleanup = () => {
        if (!disconnect) return;
        disconnect = null;
        disposed = true;
        if (timer) clearTimeout(timer);
        unsubscribeCallState();
        unsubscribeIncoming();
        callController?.abort();
        callController = null;
      };

      disconnect = cleanup;
      return cleanup;
    };

    return {
      // state
      number: '',
      phase: 'idle',
      error: null,
      lastResult: null,
      recent: [],
      pbx: null,
      pbxOffline: false,
      callState: null,
      incomingCall: null,
      routeTarget: '',
      diverting: false,
      divertFeedback: null,
      hangingUp: false,
      hangupFeedback: null,
      theme: readInitialTheme(),

      // keypad / input actions
      append: (key) => {
        set((state) => ({ number: `${state.number}${key}` }));
        resetFeedback();
      },
      backspace: () => {
        set((state) => ({ number: state.number.slice(0, -1) }));
        resetFeedback();
      },
      clear: () => {
        set({ number: '' });
        resetFeedback();
      },
      input: (value) => {
        // Keep the editable field in sync with what the backend accepts.
        set({ number: value.replace(/[^0-9+*#\s().-]/g, '') });
        resetFeedback();
      },
      selectRecent: (value) => {
        set({ number: value });
        resetFeedback();
      },
      setRouteTarget: (target) => set({ routeTarget: target }),

      // call lifecycle
      startCall: async () => {
        if (get().phase === 'calling') return;

        const destination = normalizeDestination(get().number);
        if (!destination) {
          set({ phase: 'error', error: 'Inserisci un numero da chiamare.' });
          return;
        }
        if (!VALID_NUMBER.test(destination)) {
          set({
            phase: 'error',
            error: 'Numero non valido: usa da 1 a 32 caratteri tra cifre, +, * e #.',
          });
          return;
        }

        callController?.abort();
        const controller = new AbortController();
        callController = controller;

        set({
          phase: 'calling',
          error: null,
          lastResult: null,
          callState: null,
          hangupFeedback: null,
        });

        try {
          const result = await makeCall(
            options.apiBaseUrl(),
            destination,
            controller.signal,
          );
          set({ phase: 'success', lastResult: result });
          remember(destination);
          options.onCallStarted?.(result);
        } catch (err) {
          if (controller.signal.aborted) return;
          const message =
            err instanceof Error ? err.message : 'Chiamata non riuscita.';
          set({ phase: 'error', error: message });
          options.onError?.(message);
        } finally {
          if (callController === controller) callController = null;
        }
      },

      hangup: async () => {
        if (get().hangingUp) return;

        set({ hangingUp: true, hangupFeedback: null });

        try {
          await hangupCall(options.apiBaseUrl());
          clearIncomingCall();
          clearOutgoingCall();
        } catch (err) {
          const message =
            err instanceof Error ? err.message : 'Chiusura non riuscita.';
          set({ hangupFeedback: message });
        } finally {
          set({ hangingUp: false });
        }
      },

      divertIncoming: async () => {
        const call = get().incomingCall;
        const target = get().routeTarget;
        if (!call || !target || get().diverting) return;

        set({ diverting: true, divertFeedback: null });

        try {
          await divertCall(options.apiBaseUrl(), call.participantId, target);
          // The call is no longer ours to handle: leave the interface clean.
          clearIncomingCall();
        } catch (err) {
          const message =
            err instanceof Error ? err.message : 'Inoltro non riuscito.';
          set({ divertFeedback: { message, error: true } });
        } finally {
          set({ diverting: false });
        }
      },

      // theme preference
      chooseTheme: (next) => {
        if (get().theme === next) return;
        set({ theme: next });
        persistTheme(next);
        options.onThemeChange?.(next);
      },
      syncTheme: (incoming) => {
        if (!isDialerTheme(incoming) || get().theme === incoming) return;
        set({ theme: incoming });
        persistTheme(incoming);
      },

      // subscriptions
      connect,
    };
  });
}

export type DialerStore = ReturnType<typeof createDialerStore>;
