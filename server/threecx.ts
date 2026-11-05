import { EventEmitter } from 'node:events';
import axios from 'axios';
import WebSocket from 'ws';
import type { AppConfig } from './config.js';

interface TokenPayload {
  access_token?: string;
  expires_in?: number;
}

export interface ThreeCxStatus {
  connected: boolean;
  authenticated: boolean;
  extension: string;
  pbxHost: string;
  lastError: string | null;
  pendingRequests: number;
}

export type CallPhase = 'ringing' | 'dialing' | 'active' | 'ended';

export interface CallState {
  phase: CallPhase;
  direction: 'incoming' | 'outgoing';
  destination: string;
  extension: string;
  callId: number | null;
  participantId: number | null;
  status: string | null;
  at: string;
}

export interface IncomingCall {
  participantId: number;
  sourceDn: string;
  callId: number;
  status: string;
  callerId: string;
  callerName: string;
  did: string;
  targets: string[];
  at: string;
}

interface PendingListenerRequest {
  resolve: (value: unknown) => void;
  reject: (error: Error) => void;
  timer: NodeJS.Timeout;
}

interface CallParticipant {
  id?: number;
  callid?: number;
  legid?: number;
  status?: string;
  party_dn?: string;
  dn?: string;
}

interface RoutedCall {
  callId: number;
  destination: string;
  extension: string;
  resultParticipantId: number;
  participantIds: Set<number>;
  internalParticipantId?: number;
  refreshTimer?: NodeJS.Timeout;
}

interface CallSession {
  id: number;
  socket: WebSocket;
  destination: string;
  extension: string;
  callId?: number;
  participantId?: number;
  internalParticipantId?: number;
  targetParticipantId?: number;
  pollId: number;
  pollTimer?: NodeJS.Timeout;
  seenParticipants: boolean;
  hadTargetLeg: boolean;
  emptyPolls: number;
  lastPhase?: CallPhase;
  ended: boolean;
}

export class ThreeCxError extends Error {
  readonly statusCode?: number;
  readonly response?: unknown;

  constructor(message: string, statusCode?: number, response?: unknown) {
    super(message);
    this.name = 'ThreeCxError';
    this.statusCode = statusCode;
    this.response = response;
  }
}

/**
 * A dedicated socket is kept for the whole call. `3cx.js` keeps its process (and
 * therefore its socket) alive for as long as the call lasts; four hours is well
 * beyond any realistic call and prevents leaking sockets forever.
 */
const CALL_SOCKET_TTL_MS = 4 * 60 * 60 * 1000;

/**
 * 3CX Call Control client.
 *
 * This intentionally mirrors the working `3cx.js` script:
 *   1. request a fresh OAuth token
 *   2. open a new `/callcontrol/ws` WebSocket
 *   3. send `{ Path, RequestData }` on `open`
 *   4. keep that socket open for the duration of the call
 *
 * There is deliberately no shared/long-lived Call Control socket. 3CX
 * invalidates older tokens when it issues a new one for the same client, and
 * mixing a long-lived status socket with per-call sockets caused calls to be
 * accepted but then torn down before the destination leg was routed.
 */
export class ThreeCxClient extends EventEmitter {
  private token: string | null = null;
  private tokenExpiresAt = 0;
  private lastError: string | null = null;
  private stopped = false;
  private readonly callSockets = new Set<WebSocket>();
  private readonly callSessions = new Map<WebSocket, CallSession>();
  private nextCallSessionId = 1;
  /** Serializes token fetch + WebSocket handshake pairs. */
  private connectionQueue: Promise<unknown> = Promise.resolve();

  /** Persistent socket used only to receive incoming-call events. */
  private listenerSocket: WebSocket | null = null;
  private listenerConnecting: Promise<void> | null = null;
  private listenerReconnectTimer: NodeJS.Timeout | null = null;
  private listenerReconnectAttempts = 0;
  private listenerStopped = false;
  private listenerRequestCounter = 0;
  private readonly listenerPending = new Map<string, PendingListenerRequest>();
  private readonly incomingCalls = new Map<number, IncomingCall>();
  private readonly incomingLookups = new Map<number, number>();
  /** Participants created by routing an incoming call to an internal. */
  private readonly routedParticipants = new Map<number, RoutedCall>();
  private availableTargets: string[] = [];
  private extensionsFetchedAt = 0;

  constructor(private readonly config: AppConfig) {
    super();
  }

  getStatus(): ThreeCxStatus {
    const callSocketOpen = [...this.callSockets].some(
      (socket) => socket.readyState === WebSocket.OPEN,
    );
    const listenerOpen = this.listenerSocket?.readyState === WebSocket.OPEN;
    const tokenValid = Boolean(this.token && Date.now() < this.tokenExpiresAt);

    return {
      connected: callSocketOpen || listenerOpen || tokenValid,
      authenticated: Boolean(this.token),
      extension: this.config.extension,
      pbxHost: this.config.pbxHost,
      lastError: this.lastError,
      pendingRequests: this.listenerPending.size,
    };
  }

  /** Currently ringing incoming calls, so a late-connecting dialer can catch up. */
  getIncomingCalls(): IncomingCall[] {
    return [...this.incomingCalls.values()];
  }

  /**
   * Internals discovered from 3CX `/callcontrol`. Falls back to the configured
   * `PBX_ROUTE_TARGETS` if discovery has not succeeded yet.
   */
  getAvailableTargets(): string[] {
    return this.availableTargets.length > 0
      ? [...this.availableTargets]
      : [...this.config.routeTargets];
  }

  /**
   * Validates the credentials without opening a Call Control socket, so the
   * status pill can show "PBX connesso" before the first call.
   */
  async prime(): Promise<void> {
    try {
      await this.getToken(true);
      this.lastError = null;
      this.emit('status', this.getStatus());
    } catch (error) {
      this.lastError = errorText(error);
      this.emit('status', this.getStatus());
      throw error;
    }
  }

  /**
   * Starts the persistent listener that receives incoming-call events on the
   * service-principal DN (e.g. `a21`). It reconnects automatically.
   */
  startIncomingListener(): void {
    this.listenerStopped = false;
    void this.ensureListenerConnected().catch((error: unknown) => {
      console.warn(
        '[3cx] listener chiamate in ingresso non connesso:',
        errorText(error),
      );
    });
  }

  /**
   * Routes an incoming call to an internal.
   *
   * The Route Point (a21) answers the caller almost immediately, so the
   * participant is normally `Connected` by the time the operator chooses.
   * `divert` only works on a Ringing leg (422 otherwise); `routeto` works for
   * both Ringing and Connected legs and replaces the Route Point when the
   * destination answers.
   *
   *   Path: /callcontrol/{appDn}/participants/{id}/routeto
   *   RequestData: { destination, reason, timeout }
   */
  async divertIncomingCall(participantId: number, destination: string): Promise<unknown> {
    const incoming = this.incomingCalls.get(participantId);
    if (!incoming) {
      throw new ThreeCxError(
        'La chiamata in ingresso non è più disponibile. Potrebbe essere già stata risposta o chiusa.',
      );
    }

    if (this.listenerSocket?.readyState !== WebSocket.OPEN) {
      await this.ensureListenerConnected();
    }

    const socket = this.listenerSocket;
    if (!socket || socket.readyState !== WebSocket.OPEN) {
      throw new ThreeCxError('Listener 3CX non connesso.');
    }

    const requestId = `divert-${Date.now()}-${++this.listenerRequestCounter}`;
    const path = `/callcontrol/${incoming.sourceDn}/participants/${participantId}/routeto`;

    const result = await this.sendListenerRequest(socket, requestId, path, {
      destination,
      // 3CX requires a reason for the call history. This call is being
      // routed because its DID matched the configured inbound DID.
      reason: 'BasedOnDID',
      timeout: 60,
    });

    const response = result as { result?: CallParticipant } | null | undefined;
    const routed = response?.result;

    if (routed && typeof routed.id === 'number') {
      const routedCall: RoutedCall = {
        callId: incoming.callId,
        destination: incoming.callerId || incoming.did,
        extension: routed.dn || destination,
        resultParticipantId: routed.id,
        participantIds: new Set([routed.id]),
      };
      this.routedParticipants.set(routed.id, routedCall);

      // The incoming call is now the routed leg: keep the line busy until that
      // leg is removed, instead of showing "Linea libera" right away.
      this.emit('call-state', {
        phase: 'active',
        direction: 'incoming',
        destination: routedCall.destination,
        extension: routedCall.extension,
        callId: routedCall.callId,
        participantId: routedCall.resultParticipantId,
        status: routed.status ?? 'Connected',
        at: new Date().toISOString(),
      } satisfies CallState);

      // The `result` is normally the external leg. Read the DN's participants
      // so we also know the real internal leg (the one to drop on hangup).
      this.queryRoutedParticipants(routedCall);
    }

    this.incomingCalls.delete(participantId);
    this.emit('incoming-call-ended', { participantId });
    return result;
  }

  /** Hangs up whichever call is currently active (incoming or outgoing). */
  async hangup(): Promise<unknown> {
    const activeRouted = [...this.routedParticipants.values()][0];
    if (activeRouted && activeRouted.internalParticipantId === undefined) {
      const alreadyEnded = await this.refreshRoutedParticipants(activeRouted);
      if (alreadyEnded) {
        this.finishRoutedCall(activeRouted, null);
        return null;
      }
    }

    const target = this.resolveHangupTarget();
    if (!target) {
      throw new ThreeCxError('Nessuna chiamata attiva da terminare.');
    }

    if (this.listenerSocket?.readyState !== WebSocket.OPEN) {
      await this.ensureListenerConnected();
    }

    const socket = this.listenerSocket;
    if (!socket || socket.readyState !== WebSocket.OPEN) {
      throw new ThreeCxError('Listener 3CX non connesso.');
    }

    const routed = [...this.routedParticipants.values()].find(
      (item) =>
        item.participantIds.has(target.participantId) ||
        item.resultParticipantId === target.participantId,
    );

    // Try the internal leg first, then any other known leg. A routed call can
    // expose a route-point/external leg that rejects `drop` with 424, while the
    // internal device leg is the one that actually terminates the call.
    const candidates = new Set<number>([target.participantId]);
    if (routed) {
      if (routed.internalParticipantId !== undefined) {
        candidates.add(routed.internalParticipantId);
      }
      for (const id of routed.participantIds) candidates.add(id);
      candidates.add(routed.resultParticipantId);
    }
    if (target.session) {
      if (target.session.internalParticipantId !== undefined) {
        candidates.add(target.session.internalParticipantId);
      }
      if (target.session.targetParticipantId !== undefined) {
        candidates.add(target.session.targetParticipantId);
      }
      if (target.session.participantId !== undefined) {
        candidates.add(target.session.participantId);
      }
    }

    let result: unknown = null;
    let lastError: unknown = null;
    let droppedId = target.participantId;

    for (const participantId of candidates) {
      const requestId = `hangup-${Date.now()}-${++this.listenerRequestCounter}`;
      const path = `/callcontrol/${target.sourceDn}/participants/${participantId}/drop`;
      console.log(`[3cx] hangup drop ${target.sourceDn}/participants/${participantId}`);
      try {
        // Action requests must carry RequestData, even for a parameterless
        // action such as `drop`. Omitting it makes 3CX answer 424.
        result = await this.sendListenerRequest(socket, requestId, path, {});
        droppedId = participantId;
        lastError = null;
        break;
      } catch (error) {
        console.warn(
          `[3cx] hangup drop ${participantId} fallito:`,
          errorText(error),
        );
        lastError = error;
      }
    }

    if (lastError) throw lastError;

    // Make the UI update immediately; the 3CX Remove event will follow.
    if (target.kind === 'incoming') {
      const incoming = this.incomingCalls.get(target.participantId);
      if (incoming) {
        this.incomingCalls.delete(target.participantId);
        this.emit('incoming-call-ended', { participantId: target.participantId });
      }
    } else if (target.kind === 'routed' && routed) {
      this.finishRoutedCall(routed, droppedId);
    } else if (target.session) {
      this.finishCallSession(target.session, null);
    }

    return result;
  }

  private resolveHangupTarget():
    | {
        kind: 'incoming' | 'routed' | 'outgoing';
        sourceDn: string;
        participantId: number;
        session?: CallSession;
      }
    | null {
    const incoming = [...this.incomingCalls.values()][0];
    if (incoming) {
      return {
        kind: 'incoming',
        sourceDn: incoming.sourceDn,
        participantId: incoming.participantId,
      };
    }

    const routed = [...this.routedParticipants.values()][0];
    if (routed) {
      return {
        kind: 'routed',
        sourceDn: routed.extension,
        participantId:
          routed.internalParticipantId ??
          [...routed.participantIds][0] ??
          routed.resultParticipantId,
      };
    }

    const sessions = [...this.callSessions.values()];
    const session =
      sessions.find((item) => item.internalParticipantId !== undefined) ??
      sessions.find((item) => item.participantId !== undefined);

    const participantId =
      session?.targetParticipantId ??
      session?.internalParticipantId ??
      session?.participantId;
    if (!session || participantId === undefined) return null;

    return {
      kind: 'outgoing',
      sourceDn: session.extension,
      participantId,
      session,
    };
  }

  private sendListenerRequest(
    socket: WebSocket,
    requestId: string,
    path: string,
    requestData?: Record<string, unknown>,
  ): Promise<unknown> {
    return new Promise<unknown>((resolve, reject) => {
      const timer = setTimeout(() => {
        this.listenerPending.delete(requestId);
        reject(new ThreeCxError('Il PBX non ha risposto al comando.'));
      }, this.config.requestTimeoutMs);
      timer.unref();

      this.listenerPending.set(requestId, { resolve, reject, timer });

      socket.send(
        JSON.stringify({
          RequestID: requestId,
          Path: path,
          ...(requestData ? { RequestData: requestData } : {}),
        }),
        (error) => {
          if (!error) return;
          clearTimeout(timer);
          this.listenerPending.delete(requestId);
          reject(new ThreeCxError(`Invio comando al PBX fallito: ${error.message}`));
        },
      );
    });
  }

  /**
   * Places a third-party call: 3CX rings `PBX_EXTENSION` first and connects the
   * destination once that extension answers.
   */
  async makeCall(destination: string): Promise<unknown> {
    const socket = await this.openCallSocket(destination);

    try {
      // Exact payload used by the working 3cx.js script. No RequestID: 3CX does
      // not need it to place the call, and the script never sends it.
      const result = await this.sendOnSocket(
        socket,
        `/callcontrol/${this.config.extension}/makecall`,
        { destination },
      );

      const session = this.callSessions.get(socket);
      if (session) this.startCallPolling(session);

      return result;
    } catch (error) {
      const session = this.callSessions.get(socket);
      if (session) this.finishCallSession(session, null);
      throw error;
    }
  }

  stop(): void {
    this.stopped = true;
    this.listenerStopped = true;
    this.clearListenerReconnect();
    this.closeListenerSocket();
    this.rejectListenerPending(new ThreeCxError('Servizio in chiusura.'));
    this.incomingCalls.clear();
    for (const socket of [...this.callSockets]) this.closeCallSocket(socket);
    this.lastError = null;
    this.emit('status', this.getStatus());
  }

  /** Serializes token fetch + WebSocket handshake pairs. */
  private enqueue<T>(task: () => Promise<T>): Promise<T> {
    const run = this.connectionQueue.then(task, task);
    this.connectionQueue = run.then(
      () => undefined,
      () => undefined,
    );
    return run;
  }

  /**
   * Opens a fresh authenticated Call Control socket for a single call. This is
   * the same lifecycle used by the working `3cx.js` script.
   */
  private openCallSocket(destination: string): Promise<WebSocket> {
    return this.enqueue(async () => {
      if (this.stopped) {
        throw new ThreeCxError('Client 3CX fermato.');
      }

      const socket = await this.openSocketWithFreshToken();
      this.callSockets.add(socket);

      const session: CallSession = {
        id: this.nextCallSessionId++,
        socket,
        destination,
        extension: this.config.extension,
        pollId: 0,
        seenParticipants: false,
        hadTargetLeg: false,
        emptyPolls: 0,
        ended: false,
      };
      this.callSessions.set(socket, session);

      socket.on('message', (data) => this.handleCallEvent(session, data));

      const timer = setTimeout(() => {
        this.closeCallSocket(socket);
      }, CALL_SOCKET_TTL_MS);
      timer.unref();

      socket.once('close', (code, reason) => {
        clearTimeout(timer);
        this.callSockets.delete(socket);

        const current = this.callSessions.get(socket);
        if (current && !current.ended && current.seenParticipants) {
          this.finishCallSession(current, null);
        }
        this.callSessions.delete(socket);

        this.emit(
          'client-close',
          `WebSocket chiamata 3CX chiuso (${code}${
            reason.length ? `: ${reason.toString()}` : ''
          })`,
        );
        this.emit('status', this.getStatus());
      });
      socket.on('error', (error) => {
        this.lastError = error.message;
        this.emit('client-error', error);
        this.emit('status', this.getStatus());
      });

      this.emit('status', this.getStatus());
      return socket;
    });
  }

  /**
   * Opens a WebSocket with a brand-new token. 3CX invalidates older tokens as
   * soon as it issues a new one, so a cached token cannot be used for a new
   * handshake when another process (or another call) refreshed it in between.
   */
  private async openSocketWithFreshToken(): Promise<WebSocket> {
    const token = await this.getToken(true);
    const socket = new WebSocket(`wss://${this.config.pbxHost}/callcontrol/ws`, {
      headers: {
        Authorization: `Bearer ${token}`,
        Origin: `https://${this.config.pbxHost}`,
      },
      handshakeTimeout: 15_000,
    });

    try {
      await this.awaitSocketOpen(socket);
    } catch (error) {
      this.token = null;
      this.tokenExpiresAt = 0;
      this.closeCallSocket(socket);
      throw error;
    }

    return socket;
  }

  private awaitSocketOpen(socket: WebSocket): Promise<void> {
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

  private async getToken(forceRefresh = false): Promise<string> {
    if (!forceRefresh && this.token && Date.now() < this.tokenExpiresAt - 60_000) {
      return this.token;
    }

    const body = new URLSearchParams({
      grant_type: 'client_credentials',
      client_id: this.config.clientId,
      client_secret: this.config.clientSecret,
    });
    if (this.config.scope) body.set('scope', this.config.scope);

    let status: number;
    let payload: TokenPayload | unknown;
    try {
      // axios is what the working 3cx.js script uses.
      const response = await axios.post<TokenPayload>(
        `https://${this.config.pbxHost}/connect/token`,
        body,
        {
          headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
          timeout: this.config.tokenTimeoutMs,
          validateStatus: () => true,
        },
      );
      status = response.status;
      payload = response.data;
    } catch (error) {
      throw new ThreeCxError(`Richiesta token 3CX fallita: ${errorText(error)}`);
    }

    if (status < 200 || status >= 300) {
      const detail =
        typeof payload === 'string' && payload && !payload.startsWith('<')
          ? `: ${payload.slice(0, 300)}`
          : '';
      const message =
        status >= 500
          ? `Il PBX non è raggiungibile (${status} dal gateway).`
          : `3CX ha rifiutato le credenziali o lo scope (${status})${detail}.`;
      throw new ThreeCxError(message, status, payload);
    }

    const tokenPayload = payload as TokenPayload;
    if (!tokenPayload?.access_token) {
      throw new ThreeCxError('La risposta di 3CX non contiene un access_token.');
    }

    this.token = tokenPayload.access_token;
    this.tokenExpiresAt = Date.now() + (tokenPayload.expires_in ?? 3600) * 1000;
    return this.token;
  }

  /**
   * Fire-and-forget command, exactly like `3cx.js` does:
   * `{ Path, RequestData }` with no extra fields.
   */
  private sendOnSocket(
    socket: WebSocket,
    path: string,
    data: Record<string, unknown>,
  ): Promise<null> {
    if (socket.readyState !== WebSocket.OPEN) {
      return Promise.reject(new ThreeCxError('WebSocket 3CX non connesso.'));
    }

    const message = {
      Path: path,
      RequestData: data,
    };

    return new Promise<null>((resolve, reject) => {
      socket.send(JSON.stringify(message), (error) => {
        if (error) {
          reject(new ThreeCxError(`Invio comando al PBX fallito: ${error.message}`));
          return;
        }
        resolve(null);
      });
    });
  }

  private ensureListenerConnected(): Promise<void> {
    if (this.listenerSocket?.readyState === WebSocket.OPEN) {
      return Promise.resolve();
    }
    if (this.listenerConnecting) return this.listenerConnecting;

    this.listenerConnecting = this.connectListener()
      .catch((error: unknown) => {
        if (!this.listenerStopped) this.scheduleListenerReconnect();
        throw error;
      })
      .finally(() => {
        this.listenerConnecting = null;
      });

    return this.listenerConnecting;
  }

  private async connectListener(): Promise<void> {
    this.clearListenerReconnect();
    this.closeListenerSocket();

    const socket = await this.openSocketWithFreshToken();
    this.listenerSocket = socket;
    this.listenerReconnectAttempts = 0;
    this.lastError = null;

    socket.on('message', (data) => {
      this.handleMessage(data);
      this.handleListenerMessage(data);
    });
    socket.on('close', (code, reason) => this.handleListenerClose(code, reason));
    socket.on('error', (error) => {
      this.lastError = error.message;
      this.emit('client-error', error);
      this.emit('status', this.getStatus());
    });

    this.emit('status', this.getStatus());
    this.requestExtensionList();
  }

  private requestExtensionList(): void {
    const socket = this.listenerSocket;
    if (!socket || socket.readyState !== WebSocket.OPEN) return;

    const requestId = `incoming-list-${++this.listenerRequestCounter}`;
    socket.send(
      JSON.stringify({ RequestID: requestId, Path: '/callcontrol' }),
      (error) => {
        if (error) this.emit('client-error', error);
      },
    );
  }

  private handleListenerMessage(raw: WebSocket.RawData): void {
    let message: {
      event?: { event_type?: number; entity?: string | null; attached_data?: unknown };
    };
    try {
      message = JSON.parse(raw.toString()) as typeof message;
    } catch {
      return;
    }

    const event = message.event;
    if (!event) return;

    if (event.event_type === 4 && event.attached_data) {
      this.handleListenerResponse(event.attached_data as Record<string, unknown>);
      return;
    }

    const entity = typeof event.entity === 'string' ? event.entity : null;
    if (!entity) return;

    const match = /^\/callcontrol\/([^/]+)\/participants\/(\d+)$/.exec(entity);
    if (!match) return;

    const sourceDn = match[1];
    const participantId = Number(match[2]);
    if (!Number.isFinite(participantId)) return;

    if (event.event_type === 1) {
      // A routed incoming call ends when its internal leg (or the whole call)
      // disappears. Do not wait only for the external leg.
      const routed = [...this.routedParticipants.values()].find(
        (item) =>
          item.participantIds.has(participantId) ||
          item.resultParticipantId === participantId,
      );
      if (routed) {
        routed.participantIds.delete(participantId);
        this.scheduleRoutedRefresh(routed, participantId);
      } else {
        // A leg on the routed extension disappeared but we had not recorded its
        // id yet. Re-read after a short grace period: an answering leg can be
        // replaced while the conversation continues on another participant.
        const routedOnDn = [...this.routedParticipants.values()].find(
          (item) => item.extension === sourceDn,
        );
        if (routedOnDn) this.scheduleRoutedRefresh(routedOnDn, participantId);
      }

      if (sourceDn !== this.config.appDn) return;

      const incoming = this.incomingCalls.get(participantId);
      if (incoming) {
        this.incomingCalls.delete(participantId);
        this.emit('incoming-call-ended', { participantId });
      }
      this.incomingLookups.delete(participantId);
      return;
    }

    if (sourceDn !== this.config.appDn || event.event_type !== 0) return;

    if (Date.now() - this.extensionsFetchedAt > 5 * 60_000) {
      this.requestExtensionList();
    }

    // Refresh even if the call is already shown: the participant may stop
    // ringing (answered elsewhere, timeout, …) and the panel must close.
    const lastLookup = this.incomingLookups.get(participantId) ?? 0;
    if (Date.now() - lastLookup < 1_000) return;
    this.incomingLookups.set(participantId, Date.now());
    this.queryIncomingParticipant(sourceDn, participantId);
  }

  private handleListenerResponse(data: Record<string, unknown>): void {
    const requestId = typeof data.RequestID === 'string' ? data.RequestID : null;
    const path = typeof data.Path === 'string' ? data.Path : null;

    if (requestId?.startsWith('incoming-list-')) {
      const list = data.Response;
      if (!Array.isArray(list)) return;

      const targets = new Set<string>();
      for (const entry of list) {
        if (!entry || typeof entry !== 'object') continue;
        const dn = entry as { dn?: unknown; type?: unknown };
        if (typeof dn.dn !== 'string' || dn.dn === this.config.appDn) continue;
        if (typeof dn.type !== 'string' || !/extension/i.test(dn.type)) continue;
        targets.add(dn.dn);
      }

      this.availableTargets = [...targets].sort((a, b) =>
        a.localeCompare(b, undefined, { numeric: true }),
      );
      this.extensionsFetchedAt = Date.now();
      this.emit('extensions', [...this.availableTargets]);
      return;
    }

    if (requestId?.startsWith('routed-get-') && Array.isArray(data.Response)) {
      const callId = Number(requestId.split('-')[2]);
      const routed = [...this.routedParticipants.values()].find(
        (item) => item.callId === callId,
      );
      if (routed) this.applyRoutedParticipants(routed, data.Response);
      return;
    }

    if (requestId && this.listenerPending.has(requestId)) {
      const pending = this.listenerPending.get(requestId)!;
      clearTimeout(pending.timer);
      this.listenerPending.delete(requestId);

      const statusCode = typeof data.StatusCode === 'number' ? data.StatusCode : 0;
      const response = data.Response as
        | { finalstatus?: string; reasontext?: string }
        | null
        | undefined;

      // The call ended between the click and the command: that is a success
      // from the operator's point of view.
      if (statusCode === 404 && path?.endsWith('/drop')) {
        pending.resolve(null);
        return;
      }

      const finalstatus = response?.finalstatus;
      if (
        statusCode >= 200 &&
        statusCode < 300 &&
        (finalstatus === undefined || finalstatus === 'Success')
      ) {
        pending.resolve(response ?? null);
      } else {
        const detail =
          response?.reasontext?.trim() ||
          (response ? JSON.stringify(response) : '') ||
          `Il PBX ha rifiutato l'inoltro (${statusCode || 'errore'}).`;
        pending.reject(
          new ThreeCxError(
            `${detail} (HTTP ${statusCode || '?'})`,
            statusCode || undefined,
            response,
          ),
        );
      }
      return;
    }

    // Both our GET responses and unsolicited participant updates arrive with
    // Path=/callcontrol/{dn}/participants/{id}.
    if (path) {
      const match = /^\/callcontrol\/([^/]+)\/participants\/(\d+)$/.exec(path);
      if (!match || match[1] !== this.config.appDn) return;
      if (requestId?.startsWith('incoming-get-')) {
        this.incomingLookups.delete(Number(match[2]));
      }
      this.handleParticipantDetails(match[1], Number(match[2]), data.Response);
    }
  }

  private queryIncomingParticipant(sourceDn: string, participantId: number): void {
    const socket = this.listenerSocket;
    if (!socket || socket.readyState !== WebSocket.OPEN) return;

    const requestId = `incoming-get-${sourceDn}-${participantId}-${++this.listenerRequestCounter}`;
    socket.send(
      JSON.stringify({
        RequestID: requestId,
        Path: `/callcontrol/${sourceDn}/participants/${participantId}`,
      }),
      (error) => {
        if (!error) return;
        this.incomingLookups.delete(participantId);
        this.emit('client-error', error);
      },
    );
  }

  private queryRoutedParticipants(call: RoutedCall): void {
    const socket = this.listenerSocket;
    if (!socket || socket.readyState !== WebSocket.OPEN) return;

    const requestId = `routed-get-${call.callId}-${++this.listenerRequestCounter}`;
    socket.send(
      JSON.stringify({
        RequestID: requestId,
        Path: `/callcontrol/${call.extension}/participants`,
      }),
      (error) => {
        if (error) this.emit('client-error', error);
      },
    );
  }

  /** Returns true when no participant of the routed call remains. */
  private async refreshRoutedParticipants(call: RoutedCall): Promise<boolean> {
    if (this.listenerSocket?.readyState !== WebSocket.OPEN) {
      await this.ensureListenerConnected();
    }

    const socket = this.listenerSocket;
    if (!socket || socket.readyState !== WebSocket.OPEN) return false;

    const requestId = `routed-refresh-${Date.now()}-${++this.listenerRequestCounter}`;
    try {
      const response = await this.sendListenerRequest(
        socket,
        requestId,
        `/callcontrol/${call.extension}/participants`,
      );
      if (!Array.isArray(response)) return false;
      this.applyRoutedParticipants(call, response);
      return call.participantIds.size === 0;
    } catch {
      // Keep the previous participant information as a fallback.
      return false;
    }
  }

  private scheduleRoutedRefresh(call: RoutedCall, participantId: number): void {
    if (call.refreshTimer) clearTimeout(call.refreshTimer);
    call.refreshTimer = setTimeout(() => {
      call.refreshTimer = undefined;
      void this.refreshRoutedParticipants(call).then((ended) => {
        if (ended) this.finishRoutedCall(call, participantId);
      });
    }, 500);
    call.refreshTimer.unref();
  }

  private applyRoutedParticipants(call: RoutedCall, rawResponse: unknown): void {
    if (!Array.isArray(rawResponse)) return;

    const ids = new Set<number>();
    let internalParticipantId: number | undefined;

    for (const entry of rawResponse) {
      if (!entry || typeof entry !== 'object') continue;
      const participant = entry as CallParticipant;
      if (participant.callid !== call.callId || typeof participant.id !== 'number') {
        continue;
      }
      ids.add(participant.id);
      // The internal device leg has no party_dn; the routed/external leg has
      // the trunk DN (e.g. 10000).
      if (!participant.party_dn) {
        internalParticipantId = participant.id;
      }
    }

    call.participantIds = ids;
    call.internalParticipantId = internalParticipantId;
  }

  private finishRoutedCall(call: RoutedCall, participantId: number | null): void {
    this.routedParticipants.delete(call.resultParticipantId);
    this.emit('call-state', {
      phase: 'ended',
      direction: 'incoming',
      destination: call.destination,
      extension: call.extension,
      callId: call.callId,
      participantId,
      status: 'Ended',
      at: new Date().toISOString(),
    } satisfies CallState);
  }

  private handleParticipantDetails(
    sourceDn: string,
    participantId: number,
    rawResponse: unknown,
  ): void {
    if (sourceDn !== this.config.appDn) return;
    if (!rawResponse || typeof rawResponse !== 'object') return;

    const participant = rawResponse as CallParticipant & {
      party_did?: string;
      party_caller_id?: string;
      party_caller_name?: string;
    };

    const did = normalizeDid(participant.party_did ?? '');
    if (this.config.incomingDid && did !== this.config.incomingDid) return;

    const status = String(participant.status ?? '');
    // A Route Point can answer the caller by itself: Ringing becomes Connected
    // while it waits for routing. Both states are still actionable via routeto.
    const routable = /^(ringing|connected|hold|held)$/i.test(status);

    if (!routable) {
      if (this.incomingCalls.has(participantId)) {
        this.incomingCalls.delete(participantId);
        this.emit('incoming-call-ended', { participantId });
      }
      return;
    }

    const existing = this.incomingCalls.get(participantId);
    if (existing) {
      const previousStatus = existing.status;
      existing.status = status;
      if (typeof participant.callid === 'number') existing.callId = participant.callid;
      if (previousStatus !== status) {
        // Ringing → Connected happens automatically on the Route Point. Keep
        // the dialer's line indicator in sync.
        this.emit('incoming-call', { ...existing });
      }
      return;
    }

    const incoming: IncomingCall = {
      participantId,
      sourceDn,
      callId: participant.callid ?? 0,
      status,
      callerId: participant.party_caller_id ?? '',
      callerName: participant.party_caller_name || participant.party_caller_id || 'Sconosciuto',
      did,
      targets: this.getAvailableTargets(),
      at: new Date().toISOString(),
    };

    this.incomingCalls.set(participantId, incoming);
    this.emit('incoming-call', incoming);
  }

  private handleListenerClose(code: number, reason: Buffer): void {
    if (this.listenerSocket) {
      this.listenerSocket.removeAllListeners();
      this.listenerSocket = null;
    }

    this.rejectListenerPending(
      new ThreeCxError(
        `WebSocket 3CX per chiamate in ingresso chiuso (${code}${
          reason.length ? `: ${reason.toString()}` : ''
        }).`,
      ),
    );
    this.emit('status', this.getStatus());

    if (!this.listenerStopped) this.scheduleListenerReconnect();
  }

  private scheduleListenerReconnect(): void {
    if (this.listenerStopped || this.listenerReconnectTimer) return;

    const delay = Math.min(
      1_000 * 2 ** Math.min(this.listenerReconnectAttempts, 5),
      30_000,
    );
    this.listenerReconnectAttempts += 1;

    this.listenerReconnectTimer = setTimeout(() => {
      this.listenerReconnectTimer = null;
      this.ensureListenerConnected().catch((error: unknown) => {
        this.lastError = errorText(error);
        this.emit('status', this.getStatus());
        this.scheduleListenerReconnect();
      });
    }, delay);
    this.listenerReconnectTimer.unref();
  }

  private clearListenerReconnect(): void {
    if (!this.listenerReconnectTimer) return;
    clearTimeout(this.listenerReconnectTimer);
    this.listenerReconnectTimer = null;
  }

  private closeListenerSocket(): void {
    const socket = this.listenerSocket;
    this.listenerSocket = null;

    if (this.listenerPending.size > 0) {
      this.rejectListenerPending(new ThreeCxError('Listener 3CX chiuso.'));
    }
    if (!socket) return;

    socket.removeAllListeners();
    socket.on('error', () => undefined);

    try {
      if (socket.readyState === WebSocket.CONNECTING) socket.terminate();
      else socket.close(1000, 'listener shutdown');
    } catch {
      // The socket is already gone.
    }
  }

  private rejectListenerPending(error: Error): void {
    for (const pending of this.listenerPending.values()) {
      clearTimeout(pending.timer);
      pending.reject(error);
    }
    this.listenerPending.clear();
  }

  private startCallPolling(session: CallSession): void {
    if (session.ended || session.pollTimer) return;

    const poll = () => {
      if (session.ended || session.socket.readyState !== WebSocket.OPEN) return;
      session.socket.send(
        JSON.stringify({
          RequestID: `call-${session.id}-${++session.pollId}`,
          Path: '/callcontrol',
        }),
      );
    };

    poll();
    session.pollTimer = setInterval(poll, 1_000);
    session.pollTimer.unref();
  }

  private handleCallEvent(session: CallSession, raw: WebSocket.RawData): void {
    let message: { event?: { attached_data?: Record<string, unknown> | null } };
    try {
      message = JSON.parse(raw.toString()) as typeof message;
    } catch {
      return;
    }

    const data = message.event?.attached_data;
    if (!data) return;

    const requestId = typeof data.RequestID === 'string' ? data.RequestID : null;
    if (requestId?.startsWith(`call-${session.id}-`)) {
      const response = data.Response;
      if (!Array.isArray(response)) return;

      const participants: CallParticipant[] = [];
      for (const entry of response) {
        if (!entry || typeof entry !== 'object') continue;
        const dn = entry as { dn?: unknown; participants?: unknown };
        if (dn.dn !== session.extension || !Array.isArray(dn.participants)) continue;
        for (const participant of dn.participants) {
          if (participant && typeof participant === 'object') {
            participants.push(participant as CallParticipant);
          }
        }
      }

      this.updateCallState(session, participants);
      return;
    }

    if (data.Path === `/callcontrol/${session.extension}/makecall`) {
      const response = data.Response as { result?: CallParticipant } | undefined;
      const result = response?.result;
      if (result) {
        if (typeof result.callid === 'number') session.callId = result.callid;
        if (typeof result.id === 'number') {
          session.participantId = result.id;
          session.internalParticipantId = result.id;
        }
      }
    }
  }

  private updateCallState(session: CallSession, all: CallParticipant[]): void {
    let participants = all;

    if (session.callId !== undefined) {
      participants = all.filter((participant) => participant.callid === session.callId);
    } else if (all.length > 0) {
      const latest = all.reduce((current, participant) =>
        (participant.id ?? 0) > (current.id ?? 0) ? participant : current,
      );
      if (typeof latest.callid === 'number') {
        session.callId = latest.callid;
        participants = all.filter((participant) => participant.callid === session.callId);
      }
    }

    if (participants.length === 0) {
      if (session.seenParticipants) {
        session.emptyPolls += 1;
        if (session.hadTargetLeg || session.emptyPolls >= 1) {
          this.finishCallSession(session, null);
        }
      }
      return;
    }

    session.seenParticipants = true;
    session.emptyPolls = 0;

    const internal = participants.find(
      (participant) =>
        participant.legid === 1 || Boolean(participant.dn && !participant.party_dn),
    );
    if (internal && typeof internal.id === 'number') {
      session.internalParticipantId = internal.id;
    }

    const target = participants.find(
      (participant) =>
        (typeof participant.legid === 'number' && participant.legid > 1) ||
        Boolean(participant.party_dn),
    );

    if (target) {
      session.hadTargetLeg = true;
      if (typeof target.id === 'number') session.targetParticipantId = target.id;
    }

    // The destination leg disappeared: the target hung up (or the call failed).
    if (session.hadTargetLeg && !target) {
      this.finishCallSession(session, participants[0] ?? null);
      return;
    }

    const active = participants.some((participant) =>
      /connected|answered|talking|established/i.test(String(participant.status ?? '')),
    );

    const phase: CallPhase = active ? 'active' : target ? 'dialing' : 'ringing';
    if (phase === session.lastPhase) return;

    session.lastPhase = phase;
    const subject = active || target ? (target ?? participants[0]) : participants[0];

    this.emit('call-state', {
      phase,
      direction: 'outgoing',
      destination: session.destination,
      extension: session.extension,
      callId: session.callId ?? null,
      participantId: subject?.id ?? null,
      status: subject?.status ?? null,
      at: new Date().toISOString(),
    } satisfies CallState);
  }

  private finishCallSession(
    session: CallSession,
    participant: CallParticipant | null,
  ): void {
    if (session.ended) return;
    session.ended = true;

    if (session.pollTimer) {
      clearInterval(session.pollTimer);
      session.pollTimer = undefined;
    }

    this.emit('call-state', {
      phase: 'ended',
      direction: 'outgoing',
      destination: session.destination,
      extension: session.extension,
      callId: session.callId ?? null,
      participantId: participant?.id ?? null,
      status: participant?.status ?? null,
      at: new Date().toISOString(),
    } satisfies CallState);

    const timer = setTimeout(() => this.closeCallSocket(session.socket), 3_000);
    timer.unref();
  }

  private handleMessage(raw: WebSocket.RawData): void {
    try {
      const message: unknown = JSON.parse(raw.toString());
      this.emit('event', message);
    } catch {
      this.emit('event', { raw: raw.toString() });
    }
  }

  private closeCallSocket(socket: WebSocket): void {
    this.callSockets.delete(socket);

    const session = this.callSessions.get(socket);
    if (session?.pollTimer) clearInterval(session.pollTimer);
    this.callSessions.delete(socket);

    socket.removeAllListeners();
    // Prevent an unhandled 'error' while tearing down a half-open socket.
    socket.on('error', () => undefined);

    try {
      if (socket.readyState === WebSocket.CONNECTING) socket.terminate();
      else socket.close(1000, 'call socket released');
    } catch {
      // The socket is already gone; nothing to do.
    }
  }
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}

function normalizeDid(value: string): string {
  return value.replace(/\D/g, '');
}
