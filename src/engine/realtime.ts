import { engineConfig, isDevAuth } from './config';
import {
  REALTIME_PING_INTERVAL_MS,
  REALTIME_RECONNECT_BASE_DELAY_MS,
  REALTIME_RECONNECT_MAX_DELAY_MS,
  REALTIME_RECONNECT_MAX_EXPONENT,
} from './constants';
import { getToken } from './session';
import type { SocketStatus } from './types';

type RealtimeHandlers = {
  onStatus: (status: SocketStatus) => void;
  onMessage: (message: unknown) => void;
};

let socket: WebSocket | null = null;
let reconnectTimer: number | null = null;
let heartbeatTimer: number | null = null;
let attempts = 0;
let started = false;
let handlers: RealtimeHandlers | null = null;

function buildUrl(): string {
  const url = new URL('/ws', window.location.href);
  url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';

  if (isDevAuth) {
    url.searchParams.set('devUser', engineConfig.devUser);
  } else {
    const token = getToken();
    if (token) {
      url.searchParams.set('access_token', token);
    }
  }

  return url.toString();
}

function clearTimers(): void {
  if (reconnectTimer !== null) {
    window.clearTimeout(reconnectTimer);
    reconnectTimer = null;
  }
  if (heartbeatTimer !== null) {
    window.clearInterval(heartbeatTimer);
    heartbeatTimer = null;
  }
}

function scheduleReconnect(): void {
  if (!started) {
    return;
  }

  const delay = Math.min(
    REALTIME_RECONNECT_MAX_DELAY_MS,
    REALTIME_RECONNECT_BASE_DELAY_MS *
      2 ** Math.min(attempts, REALTIME_RECONNECT_MAX_EXPONENT),
  );
  attempts += 1;
  reconnectTimer = window.setTimeout(connect, delay);
}

function connect(): void {
  if (!started) {
    return;
  }

  handlers?.onStatus('connecting');

  const ws = new WebSocket(buildUrl());
  socket = ws;

  ws.onopen = () => {
    attempts = 0;
    handlers?.onStatus('open');
    heartbeatTimer = window.setInterval(() => {
      if (ws.readyState === WebSocket.OPEN) {
        ws.send(JSON.stringify({ type: 'ping' }));
      }
    }, REALTIME_PING_INTERVAL_MS);
  };

  ws.onmessage = (event) => {
    try {
      handlers?.onMessage(JSON.parse(String(event.data)));
    } catch {
      // Ignore malformed frames; the next one may be valid.
    }
  };

  ws.onclose = () => {
    clearTimers();
    if (socket === ws) {
      socket = null;
    }
    handlers?.onStatus('closed');
    scheduleReconnect();
  };

  ws.onerror = () => {
    ws.close();
  };
}

export function startRealtime(nextHandlers: RealtimeHandlers): void {
  handlers = nextHandlers;
  started = true;

  if (socket && (socket.readyState === WebSocket.OPEN || socket.readyState === WebSocket.CONNECTING)) {
    return;
  }

  connect();
}

export function sendRealtime(payload: unknown): boolean {
  if (socket && socket.readyState === WebSocket.OPEN) {
    socket.send(JSON.stringify(payload));
    return true;
  }

  return false;
}

export function stopRealtime(): void {
  started = false;
  clearTimers();

  if (socket) {
    const current = socket;
    socket = null;
    current.onclose = null;
    current.close();
  }

  handlers = null;
  attempts = 0;
}
