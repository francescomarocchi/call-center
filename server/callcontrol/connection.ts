import { EventEmitter } from 'node:events';
import WebSocket from 'ws';
import type { TokenProvider } from '../auth/token-provider.js';
import type { AppConfig } from '../config.js';
import { ThreeCxError } from './errors.js';
import { PendingRequests } from './pending-requests.js';

/**
 * Adapter around the 3CX Call Control WebSocket.
 *
 * It hides the wire envelope, request-id correlation, timeouts and teardown.
 * Both the persistent listener and the per-call sockets are instances of this
 * class; the only difference is their reconnect policy, which lives in the
 * owner (the Facade).
 */
export class CallControlConnection extends EventEmitter {
  private requestCounter = 0;
  private readonly requests: PendingRequests;

  private constructor(
    private readonly socket: WebSocket,
    requestTimeoutMs: number,
  ) {
    super();
    this.requests = new PendingRequests(
      requestTimeoutMs,
      () => new ThreeCxError('Il PBX non ha risposto al comando.'),
    );
    this.wire();
  }

  static async open(
    tokenProvider: TokenProvider,
    config: AppConfig,
  ): Promise<CallControlConnection> {
    const token = await tokenProvider.get(true);
    const socket = new WebSocket(`wss://${config.pbxHost}/callcontrol/ws`, {
      headers: {
        Authorization: `Bearer ${token}`,
        Origin: `https://${config.pbxHost}`,
      },
      handshakeTimeout: 15_000,
    });

    try {
      await awaitOpen(socket);
    } catch (error) {
      tokenProvider.clear();
      try {
        socket.terminate();
      } catch {
        // The socket is already gone.
      }
      throw error;
    }

    return new CallControlConnection(socket, config.requestTimeoutMs);
  }

  get isOpen(): boolean {
    return this.socket.readyState === WebSocket.OPEN;
  }

  get pendingCount(): number {
    return this.requests.size;
  }

  /** Request/response command. Correlates the reply by `RequestID`. */
  request(path: string, data?: Record<string, unknown>): Promise<unknown> {
    if (!this.isOpen) {
      return Promise.reject(new ThreeCxError('WebSocket 3CX non connesso.'));
    }

    const requestId = `req-${Date.now()}-${++this.requestCounter}`;
    const response = this.requests.create(requestId);
    this.sendRaw(requestId, path, data, (error) => {
      this.requests.fail(requestId, error);
    });
    return response;
  }

  /**
   * Fire-and-forget command (polling, participant reads). 3CX still replies,
   * but the caller correlates it by its own prefix.
   */
  send(path: string, data?: Record<string, unknown>, requestId?: string): void {
    if (!this.isOpen) {
      this.emitError(new ThreeCxError('WebSocket 3CX non connesso.'));
      return;
    }

    this.sendRaw(
      requestId ?? `send-${Date.now()}-${++this.requestCounter}`,
      path,
      data,
      (error) => this.emitError(error),
    );
  }

  /**
   * Fire-and-forget command that must report a transport failure to the
   * caller (`makecall`), with the exact `{ Path, RequestData }` envelope used
   * by the working 3cx.js script.
   */
  sendAsync(path: string, data?: Record<string, unknown>): Promise<null> {
    if (!this.isOpen) {
      return Promise.reject(new ThreeCxError('WebSocket 3CX non connesso.'));
    }

    return new Promise<null>((resolve, reject) => {
      this.socket.send(
        this.envelope(path, data),
        (error) => {
          if (error) {
            reject(new ThreeCxError(`Invio comando al PBX fallito: ${error.message}`));
            return;
          }
          resolve(null);
        },
      );
    });
  }

  /**
   * Settles a pending request when the packet is a command response.
   * Returns true when the packet belonged to this connection's command layer.
   */
  handleResponse(data: Record<string, unknown>): boolean {
    const requestId = typeof data.RequestID === 'string' ? data.RequestID : null;
    if (!requestId || !this.requests.has(requestId)) return false;

    const path = typeof data.Path === 'string' ? data.Path : null;
    const statusCode = typeof data.StatusCode === 'number' ? data.StatusCode : 0;
    const response = data.Response as
      | { finalstatus?: string; reasontext?: string }
      | null
      | undefined;

    // The call ended between the click and the command: that is a success from
    // the operator's point of view.
    if (statusCode === 404 && path?.endsWith('/drop')) {
      this.requests.settle(requestId, null);
      return true;
    }

    const finalstatus = response?.finalstatus;
    if (
      statusCode >= 200 &&
      statusCode < 300 &&
      (finalstatus === undefined || finalstatus === 'Success')
    ) {
      this.requests.settle(requestId, response ?? null);
      return true;
    }

    const detail =
      response?.reasontext?.trim() ||
      (response ? JSON.stringify(response) : '') ||
      `Il PBX ha rifiutato l'inoltro (${statusCode || 'errore'}).`;
    this.requests.fail(
      requestId,
      new ThreeCxError(
        `${detail} (HTTP ${statusCode || '?'})`,
        statusCode || undefined,
        response,
      ),
    );
    return true;
  }

  close(reason = 'connection shutdown'): void {
    this.requests.rejectAll(new ThreeCxError(reason));
    this.socket.removeAllListeners();
    this.socket.on('error', () => undefined);
    this.removeAllListeners();

    try {
      if (this.socket.readyState === WebSocket.CONNECTING) this.socket.terminate();
      else this.socket.close(1000, reason);
    } catch {
      // The socket is already gone.
    }
  }

  private emitError(error: Error): void {
    // EventEmitter throws for an unhandled 'error' event; a closed connection
    // must not crash the process if a late poll tries to send.
    if (this.listenerCount('error') > 0) this.emit('error', error);
  }

  private envelope(
    path: string,
    data?: Record<string, unknown>,
    requestId?: string,
  ): string {
    return JSON.stringify({
      ...(requestId ? { RequestID: requestId } : {}),
      Path: path,
      ...(data ? { RequestData: data } : {}),
    });
  }

  private sendRaw(
    requestId: string,
    path: string,
    data: Record<string, unknown> | undefined,
    onError: (error: ThreeCxError) => void,
  ): void {
    try {
      this.socket.send(
        this.envelope(path, data, requestId),
        (error) => {
          if (!error) return;
          onError(new ThreeCxError(`Invio comando al PBX fallito: ${error.message}`));
        },
      );
    } catch (error) {
      const message = error instanceof Error ? error.message : String(error);
      onError(new ThreeCxError(`Invio comando al PBX fallito: ${message}`));
    }
  }

  private wire(): void {
    this.socket.on('message', (data) => this.emit('message', data));
    this.socket.on('close', (code, reason) => {
      this.requests.rejectAll(
        new ThreeCxError(
          `WebSocket 3CX chiuso (${code}${
            reason.length ? `: ${reason.toString()}` : ''
          }).`,
        ),
      );
      this.emit('close', code, reason);
    });
    this.socket.on('error', (error) => this.emitError(error));
  }
}

/**
 * Factory Method + serialization: 3CX invalidates older tokens when it issues
 * a new one, so token fetch + handshake pairs must not overlap.
 */
export class CallControlConnectionFactory {
  private queue: Promise<unknown> = Promise.resolve();

  constructor(
    private readonly tokenProvider: TokenProvider,
    private readonly config: AppConfig,
  ) {}

  open(): Promise<CallControlConnection> {
    const connect = () =>
      CallControlConnection.open(this.tokenProvider, this.config);
    const run = this.queue.then(connect, connect);
    this.queue = run.then(
      () => undefined,
      () => undefined,
    );
    return run;
  }
}

function awaitOpen(socket: WebSocket): Promise<void> {
  return new Promise<void>((resolve, reject) => {
    const onOpen = () => {
      cleanup();
      resolve();
    };
    const onError = (error: Error) => {
      cleanup();
      reject(new ThreeCxError(`Connessione WebSocket 3CX fallita: ${error.message}`));
    };
    const onClose = (code: number, reason: Buffer) => {
      cleanup();
      reject(
        new ThreeCxError(
          `WebSocket 3CX chiuso durante la connessione (${code}${
            reason.length ? `: ${reason.toString()}` : ''
          }).`,
        ),
      );
    };
    const cleanup = () => {
      socket.off('open', onOpen);
      socket.off('error', onError);
      socket.off('close', onClose);
    };

    socket.once('open', onOpen);
    socket.once('error', onError);
    socket.once('close', onClose);
  });
}
