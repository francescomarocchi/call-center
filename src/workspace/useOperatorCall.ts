import { useCallback, useEffect, useRef, useState } from 'react';
import { apiBaseUrl } from './apiBase';
import {
  fetchStatus,
  hangupCall,
  makeCall,
  normalizeDestination,
  subscribeCallState,
  type CallState,
  type PbxStatus,
} from '../api';

export interface OperatorCallState {
  destination: string | null;
  placing: boolean;
  callState: CallState | null;
  hangupPending: boolean;
  error: string | null;
  start: (phone: string) => Promise<void>;
  hangup: () => Promise<void>;
  reset: () => void;
}

/**
 * Outgoing-call controller for the operator workspace. It reuses the existing
 * BFF WebSocket protocol: the browser asks the BFF to make the call, 3CX rings
 * the operator extension first, then dials the customer.
 */
export function useOperatorCall(onEnded?: () => void): OperatorCallState {
  const [destination, setDestination] = useState<string | null>(null);
  const [placing, setPlacing] = useState(false);
  const [callState, setCallState] = useState<CallState | null>(null);
  const [hangupPending, setHangupPending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const activeDestination = useRef<string | null>(null);
  const endedRef = useRef(onEnded);
  endedRef.current = onEnded;

  useEffect(() => {
    return subscribeCallState(apiBaseUrl(), (state) => {
      const active = activeDestination.current;
      if (!active || state.direction !== 'outgoing') return;
      if (normalizeDestination(state.destination) !== active) return;

      setCallState(state);
      if (state.phase === 'ended') {
        activeDestination.current = null;
        endedRef.current?.();
      }
    });
  }, []);

  const start = useCallback(async (phone: string) => {
    const target = normalizeDestination(phone);
    if (!target) {
      setError('Numero del cliente non valido.');
      return;
    }

    activeDestination.current = target;
    setDestination(target);
    setCallState(null);
    setError(null);
    setPlacing(true);

    try {
      await makeCall(apiBaseUrl(), target);
    } catch (err) {
      activeDestination.current = null;
      setDestination(null);
      setError(err instanceof Error ? err.message : 'Chiamata non riuscita.');
    } finally {
      setPlacing(false);
    }
  }, []);

  const hangup = useCallback(async () => {
    setHangupPending(true);
    setError(null);
    try {
      await hangupCall(apiBaseUrl());
      activeDestination.current = null;
      setCallState(null);
      setDestination(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Chiusura non riuscita.');
    } finally {
      setHangupPending(false);
    }
  }, []);

  const reset = useCallback(() => {
    activeDestination.current = null;
    setDestination(null);
    setCallState(null);
    setPlacing(false);
    setError(null);
  }, []);

  return {
    destination,
    placing,
    callState,
    hangupPending,
    error,
    start,
    hangup,
    reset,
  };
}

/** PBX connection indicator for the workspace header. */
export function usePbxStatus(): { pbx: PbxStatus | null; offline: boolean } {
  const [pbx, setPbx] = useState<PbxStatus | null>(null);
  const [offline, setOffline] = useState(false);

  useEffect(() => {
    let disposed = false;
    let timer: ReturnType<typeof setTimeout> | undefined;

    const poll = async () => {
      try {
        const status = await fetchStatus(apiBaseUrl());
        if (disposed) return;
        setPbx(status);
        setOffline(false);
      } catch {
        if (disposed) return;
        setPbx(null);
        setOffline(true);
      } finally {
        if (!disposed) timer = setTimeout(poll, 15_000);
      }
    };

    void poll();

    return () => {
      disposed = true;
      if (timer) clearTimeout(timer);
    };
  }, []);

  return { pbx, offline };
}
