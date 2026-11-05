import { createSignal, onCleanup, onMount } from 'solid-js';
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
import {
  lineLabel as computeLineLabel,
  lineTone as computeLineTone,
  statusLabel as computeStatusLabel,
  statusTone as computeStatusTone,
} from './selectors';

export type Phase = 'idle' | 'calling' | 'success' | 'error';

export interface DialerControllerOptions {
  /** Base URL of the backend bridge. Read lazily so it can stay reactive. */
  apiBaseUrl: () => string | undefined;
  /** localStorage key used for the recent-numbers list. */
  storageKey?: () => string | undefined;
  onCallStarted?: (result: MakeCallResult) => void;
  onError?: (message: string) => void;
}

const DEFAULT_STORAGE_KEY = 'mycarsafe-dialer:recent';
const MAX_RECENT = 5;
const VALID_NUMBER = /^\+?[0-9*#]{1,32}$/;

/**
 * Owns the dialer's state, call lifecycle and side effects. The component
 * consuming it stays responsible for rendering and user interaction only.
 */
export function createDialerController(options: DialerControllerOptions) {
  const [number, setNumber] = createSignal('');
  const [phase, setPhase] = createSignal<Phase>('idle');
  const [error, setError] = createSignal<string | null>(null);
  const [lastResult, setLastResult] = createSignal<MakeCallResult | null>(null);
  const [recent, setRecent] = createSignal<string[]>([]);
  const [pbx, setPbx] = createSignal<PbxStatus | null>(null);
  const [pbxOffline, setPbxOffline] = createSignal(false);
  const [callState, setCallState] = createSignal<CallState | null>(null);
  const [incomingCall, setIncomingCall] = createSignal<IncomingCall | null>(null);
  const [routeTarget, setRouteTarget] = createSignal('');
  const [diverting, setDiverting] = createSignal(false);
  const [divertFeedback, setDivertFeedback] = createSignal<{
    message: string;
    error: boolean;
  } | null>(null);
  const [hangingUp, setHangingUp] = createSignal(false);
  const [hangupFeedback, setHangupFeedback] = createSignal<string | null>(null);

  let callController: AbortController | null = null;

  const storageKey = () =>
    (options.storageKey?.() ?? '').trim() || DEFAULT_STORAGE_KEY;
  const sanitized = () => normalizeDestination(number());

  const resetFeedback = () => {
    setPhase('idle');
    setError(null);
    setLastResult(null);
  };

  /** Removes every trace of the outgoing call once it is over. */
  const clearOutgoingCall = () => {
    setCallState(null);
    setLastResult(null);
    setPhase('idle');
    setError(null);
    setHangupFeedback(null);
  };

  /** Removes every trace of the incoming call once it is gone. */
  const clearIncomingCall = () => {
    setIncomingCall(null);
    setDiverting(false);
    setDivertFeedback(null);
    setHangupFeedback(null);
  };

  const loadRecent = () => {
    if (typeof localStorage === 'undefined') return;
    try {
      const parsed: unknown = JSON.parse(localStorage.getItem(storageKey()) ?? '[]');
      if (!Array.isArray(parsed)) return;
      setRecent(
        parsed.filter((item): item is string => typeof item === 'string').slice(0, MAX_RECENT),
      );
    } catch {
      // A corrupt/blocked localStorage must never break the dialer.
    }
  };

  const remember = (value: string) => {
    const next = [value, ...recent().filter((item) => item !== value)].slice(0, MAX_RECENT);
    setRecent(next);
    if (typeof localStorage === 'undefined') return;
    try {
      localStorage.setItem(storageKey(), JSON.stringify(next));
    } catch {
      // Storage may be full or disabled; the call still works.
    }
  };

  const append = (key: string) => {
    setNumber((current) => `${current}${key}`);
    resetFeedback();
  };

  const backspace = () => {
    setNumber((current) => current.slice(0, -1));
    resetFeedback();
  };

  const clear = () => {
    setNumber('');
    resetFeedback();
  };

  const input = (value: string) => {
    // Keep the editable field in sync with what the backend accepts.
    setNumber(value.replace(/[^0-9+*#\s().-]/g, ''));
    resetFeedback();
  };

  const selectRecent = (value: string) => {
    setNumber(value);
    resetFeedback();
  };

  const canSubmit = () => phase() !== 'calling' && sanitized().length > 0;

  const startCall = async () => {
    if (phase() === 'calling') return;

    const destination = sanitized();
    if (!destination) {
      setPhase('error');
      setError('Inserisci un numero da chiamare.');
      return;
    }
    if (!VALID_NUMBER.test(destination)) {
      setPhase('error');
      setError('Numero non valido: usa da 1 a 32 caratteri tra cifre, +, * e #.');
      return;
    }

    callController?.abort();
    callController = new AbortController();
    setPhase('calling');
    setError(null);
    setLastResult(null);
    setCallState(null);
    setHangupFeedback(null);

    try {
      const result = await makeCall(options.apiBaseUrl(), destination, callController.signal);
      setPhase('success');
      setLastResult(result);
      remember(destination);
      options.onCallStarted?.(result);
    } catch (err) {
      if (callController?.signal.aborted) return;
      const message = err instanceof Error ? err.message : 'Chiamata non riuscita.';
      setPhase('error');
      setError(message);
      options.onError?.(message);
    } finally {
      callController = null;
    }
  };

  const lineActive = () => Boolean(incomingCall() || callState());

  const hangup = async () => {
    if (hangingUp()) return;

    setHangingUp(true);
    setHangupFeedback(null);

    try {
      await hangupCall(options.apiBaseUrl());
      clearIncomingCall();
      clearOutgoingCall();
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Chiusura non riuscita.';
      setHangupFeedback(message);
    } finally {
      setHangingUp(false);
    }
  };

  const divertIncoming = async () => {
    const call = incomingCall();
    const target = routeTarget();
    if (!call || !target || diverting()) return;

    setDiverting(true);
    setDivertFeedback(null);

    try {
      await divertCall(options.apiBaseUrl(), call.participantId, target);
      // The call is no longer ours to handle: leave the interface clean.
      clearIncomingCall();
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Inoltro non riuscito.';
      setDivertFeedback({ message, error: true });
    } finally {
      setDiverting(false);
    }
  };

  const statusTone = () => computeStatusTone(pbx(), pbxOffline());
  const statusLabel = () => computeStatusLabel(pbx(), pbxOffline());
  const lineTone = () => computeLineTone(incomingCall(), callState());
  const lineLabel = () => computeLineLabel(incomingCall(), callState());

  onMount(() => {
    loadRecent();

    const unsubscribeCallState = subscribeCallState(options.apiBaseUrl(), (state) => {
      if (state.phase === 'ended') {
        clearOutgoingCall();
        return;
      }
      setCallState(state);
    });

    const unsubscribeIncoming = subscribeIncomingCalls(options.apiBaseUrl(), (event) => {
      if (event.type === 'incoming') {
        const current = incomingCall();
        setIncomingCall(event.call);
        setHangupFeedback(null);

        // The backend re-sends the call when its status changes (Ringing →
        // Connected). Do not reset the operator's target selection then.
        if (current?.participantId !== event.call.participantId) {
          setRouteTarget(event.call.targets[0] ?? '');
          setDivertFeedback(null);
        }
        return;
      }

      if (incomingCall()?.participantId === event.participantId) {
        clearIncomingCall();
      }
    });

    let disposed = false;
    let timer: ReturnType<typeof setTimeout> | undefined;

    const poll = async () => {
      try {
        const status = await fetchStatus(options.apiBaseUrl());
        if (disposed) return;
        setPbx(status);
        setPbxOffline(false);
      } catch {
        if (disposed) return;
        setPbx(null);
        setPbxOffline(true);
      } finally {
        if (!disposed) timer = setTimeout(() => void poll(), 15_000);
      }
    };

    void poll();

    onCleanup(() => {
      disposed = true;
      if (timer) clearTimeout(timer);
      unsubscribeCallState();
      unsubscribeIncoming();
      callController?.abort();
    });
  });

  return {
    // state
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
    // derived
    sanitized,
    canSubmit,
    lineActive,
    statusTone,
    statusLabel,
    lineTone,
    lineLabel,
    // actions
    append,
    backspace,
    clear,
    input,
    selectRecent,
    setRouteTarget,
    startCall,
    hangup,
    divertIncoming,
  };
}

export type DialerController = ReturnType<typeof createDialerController>;
