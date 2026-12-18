import { engineConfig, isDevAuth } from '../../shared/lib/config';
import {
  REALTIME_PING_INTERVAL_MS,
  REALTIME_RECONNECT_BASE_DELAY_MS,
  REALTIME_RECONNECT_MAX_DELAY_MS,
  REALTIME_RECONNECT_MAX_EXPONENT,
} from '../../shared/lib/constants';
import type { RealtimeTransport, RealtimeTransportHandlers } from './realtimeTransport';
import { getToken } from '../../shared/lib/session';

/**
 * Local development/runtime WebSocket transport (`/ws`). Messages are
 * receive-only; all commands are REST calls.
 */
export class WebSocketRealtimeTransport implements RealtimeTransport {
  private socket: WebSocket | null = null;
  private reconnectTimer: number | null = null;
  private heartbeatTimer: number | null = null;
  private attempts = 0;
  private started = false;
  private handlers: RealtimeTransportHandlers | null = null;

  start(handlers: RealtimeTransportHandlers): void {
    this.handlers = handlers;
    this.started = true;

    if (
      this.socket &&
      (this.socket.readyState === WebSocket.OPEN ||
        this.socket.readyState === WebSocket.CONNECTING)
    ) {
      return;
    }

    this.clearTimers();
    if (this.socket) {
      const stale = this.socket;
      this.socket = null;
      stale.onclose = null;
      stale.onerror = null;
      stale.close();
    }
    this.attempts = 0;
    this.connect();
  }

  stop(): void {
    this.started = false;
    this.clearTimers();

    if (this.socket) {
      const current = this.socket;
      this.socket = null;
      current.onclose = null;
      current.close();
    }

    this.handlers = null;
    this.attempts = 0;
  }

  private buildUrl(): string {
    const url = engineConfig.realtimeUrl
      ? new URL(engineConfig.realtimeUrl, window.location.href)
      : new URL('/ws', window.location.href);

    if (!engineConfig.realtimeUrl) {
      url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
    }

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

  private clearTimers(): void {
    if (this.reconnectTimer !== null) {
      window.clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
    }
    if (this.heartbeatTimer !== null) {
      window.clearInterval(this.heartbeatTimer);
      this.heartbeatTimer = null;
    }
  }

  private scheduleReconnect(): void {
    if (!this.started) {
      return;
    }

    const delay = Math.min(
      REALTIME_RECONNECT_MAX_DELAY_MS,
      REALTIME_RECONNECT_BASE_DELAY_MS *
        2 ** Math.min(this.attempts, REALTIME_RECONNECT_MAX_EXPONENT),
    );
    this.attempts += 1;
    this.reconnectTimer = window.setTimeout(() => this.connect(), delay);
  }

  private connect(): void {
    if (!this.started) {
      return;
    }

    this.handlers?.onStatus('connecting');

    const ws = new WebSocket(this.buildUrl());
    this.socket = ws;

    ws.onopen = () => {
      this.attempts = 0;
      this.handlers?.onStatus('open');
      this.heartbeatTimer = window.setInterval(() => {
        if (ws.readyState === WebSocket.OPEN) {
          ws.send(JSON.stringify({ type: 'ping' }));
        }
      }, REALTIME_PING_INTERVAL_MS);
    };

    ws.onmessage = (event) => {
      try {
        this.handlers?.onMessage(JSON.parse(String(event.data)));
      } catch {
        // Ignore malformed frames; the next one may be valid.
      }
    };

    ws.onclose = () => {
      this.clearTimers();
      if (this.socket === ws) {
        this.socket = null;
      }
      this.handlers?.onStatus('closed');
      this.scheduleReconnect();
    };

    ws.onerror = () => {
      ws.close();
    };
  }
}
