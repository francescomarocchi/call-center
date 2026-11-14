import { EventEmitter } from 'node:events';
import type { RawData } from 'ws';
import { TokenProvider } from './auth/token-provider.js';
import { CallControlSendCommand } from './callcontrol/command.js';
import {
  CallControlConnection,
  CallControlConnectionFactory,
} from './callcontrol/connection.js';
import { ThreeCxError, errorText } from './callcontrol/errors.js';
import {
  extractMakeCallResult,
  isPollResponse,
  parseCallEventData,
  parseListenerPacket,
  parseParticipantEntity,
} from './callcontrol/events.js';
import { extractDnParticipants, type CallParticipant } from './callcontrol/wire.js';
import { CallHistoryService, type CallHistoryResult } from './calls/call-history.js';
import { CallJournal } from './calls/call-journal.js';
import { createCallState } from './calls/call-state.js';
import type { CallSession } from './calls/call-session.js';
import { ExtensionDirectory } from './calls/extension-directory.js';
import { HangupService, type HangupResolution } from './calls/hangup.js';
import { uniqueIds } from './calls/ids.js';
import {
  IncomingCallManager,
  type IncomingCall as IncomingCallModel,
} from './calls/incoming-calls.js';
import {
  applyMakeCallResult,
  applyOutgoingParticipants,
} from './calls/outgoing-session.js';
import type { AppConfig } from './config.js';

export { ThreeCxError } from './callcontrol/errors.js';
export type { CallPhase, CallState } from './calls/call-state.js';
export type { IncomingCall } from './calls/incoming-calls.js';

export interface ThreeCxStatus {
  connected: boolean;
  authenticated: boolean;
  extension: string;
  pbxHost: string;
  lastError: string | null;
  pendingRequests: number;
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
  private readonly tokenProvider: TokenProvider;
  private readonly connectionFactory: CallControlConnectionFactory;
  private readonly extensions: ExtensionDirectory;
  private readonly hangupService: HangupService;
  private readonly callHistory: CallHistoryService;
  private readonly callJournal: CallJournal;
  private lastError: string | null = null;
  private stopped = false;
  private readonly callConnections = new Set<CallControlConnection>();
  private readonly callSessions = new Map<CallControlConnection, CallSession>();
  private nextCallSessionId = 1;

  /** Persistent socket used only to receive incoming-call events. */
  private listener: CallControlConnection | null = null;
  private listenerConnecting: Promise<CallControlConnection> | null = null;
  private listenerReconnectTimer: NodeJS.Timeout | null = null;
  private listenerReconnectAttempts = 0;
  private listenerStopped = false;
  private readonly incoming: IncomingCallManager;

  constructor(private readonly config: AppConfig) {
    super();
    this.tokenProvider = new TokenProvider(config);
    this.connectionFactory = new CallControlConnectionFactory(
      this.tokenProvider,
      config,
    );
    this.extensions = new ExtensionDirectory({
      config,
      getConnection: () => this.ensureListenerConnection(),
      onExtensions: (targets) => this.emit('extensions', targets),
    });
    this.incoming = new IncomingCallManager({
      config,
      getConnection: () => this.ensureListenerConnection(),
      getTargets: () => this.extensions.get(),
      emitCall: (call) => this.emit('incoming-call', call),
      emitCallEnded: (participantId) =>
        this.emit('incoming-call-ended', { participantId }),
      emitState: (state) => this.emit('call-state', state),
    });
    this.hangupService = new HangupService({
      getConnection: () => this.ensureListenerConnection(),
      strategies: [
        { resolve: () => this.incoming.resolveIncomingHangup() },
        { resolve: () => this.incoming.resolveRoutedHangup() },
        { resolve: () => this.resolveOutgoingHangup() },
      ],
    });
    this.callJournal = new CallJournal(config.callJournalFile);
    this.callHistory = new CallHistoryService(
      config,
      () => this.tokenProvider.get(),
      this.callJournal,
    );
  }

  getStatus(): ThreeCxStatus {
    const callSocketOpen = [...this.callConnections].some(
      (connection) => connection.isOpen,
    );
    const listenerOpen = this.listener?.isOpen ?? false;
    const tokenValid = this.tokenProvider.isFresh();

    return {
      connected: callSocketOpen || listenerOpen || tokenValid,
      authenticated: this.tokenProvider.hasToken(),
      extension: this.config.extension,
      pbxHost: this.config.pbxHost,
      lastError: this.lastError,
      pendingRequests: this.listener?.pendingCount ?? 0,
    };
  }

  /** Currently ringing incoming calls, so a late-connecting dialer can catch up. */
  getIncomingCalls(): IncomingCallModel[] {
    return this.incoming.getIncomingCalls();
  }

  /**
   * Internals discovered from `GET /callcontrol` (`type === "Wextension"`).
   * Falls back to the optional `PBX_ROUTE_TARGETS` if discovery has not
   * succeeded yet.
   */
  getAvailableTargets(): string[] {
    return this.extensions.get();
  }

  /** Refreshes the extension list; the repository owns the cache and policy. */
  refreshAvailableTargets(force = false): Promise<string[]> {
    return this.extensions.refresh(force);
  }

  /**
   * Historical calls involving a customer number, read from 3CX XAPI
   * (`CallHistoryView`). The workspace uses this timeline inside a case.
   */
  getCallHistory(
    phone: string,
    limit?: number,
    force = false,
  ): Promise<CallHistoryResult> {
    return this.callHistory.byPhone(phone, limit, force);
  }

  /**
   * Validates the credentials without opening a Call Control socket, so the
   * status pill can show "PBX connesso" before the first call.
   */
  async prime(): Promise<void> {
    try {
      await this.tokenProvider.get(true);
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
    this.extensions.start();
    void this.ensureListenerConnection().catch((error: unknown) => {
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
    return this.incoming.divert(participantId, destination);
  }

  /** Facade: target resolution and drop attempts are delegated to strategies. */
  hangup(): Promise<unknown> {
    return this.hangupService.hangup();
  }

  private resolveOutgoingHangup(): HangupResolution {
    const sessions = [...this.callSessions.values()];
    const session =
      sessions.find((item) => item.internalParticipantId !== undefined) ??
      sessions.find((item) => item.participantId !== undefined);
    if (!session) return null;

    const participantIds = uniqueIds(
      session.targetParticipantId,
      session.internalParticipantId,
      session.participantId,
    );
    if (participantIds.length === 0) return null;

    return {
      sourceDn: session.extension,
      participantIds,
      onDropped: () => this.finishCallSession(session, null),
    };
  }

  /**
   * Places a third-party call: 3CX rings `PBX_EXTENSION` first and connects the
   * destination once that extension answers.
   */
  async makeCall(destination: string): Promise<unknown> {
    const connection = await this.openCallConnection(destination);

    try {
      const result = await new CallControlSendCommand(
        `/callcontrol/${this.config.extension}/makecall`,
        { destination },
      ).execute(connection);

      const session = this.callSessions.get(connection);
      if (session) {
        // Record the real call as soon as 3CX accepts the makecall command.
        session.journalId = await this.callJournal.start({
          phone: destination,
          extension: this.config.extension,
        });
        this.startCallPolling(session);
      }

      return result;
    } catch (error) {
      const session = this.callSessions.get(connection);
      if (session) this.finishCallSession(session, null);
      throw error;
    }
  }

  stop(): void {
    this.stopped = true;
    this.listenerStopped = true;
    this.clearListenerReconnect();
    this.extensions.stop();
    this.closeListener();
    this.incoming.clear();
    for (const connection of [...this.callConnections]) {
      this.closeCallConnection(connection);
    }
    this.lastError = null;
    this.emit('status', this.getStatus());
  }

  /**
   * Opens a fresh authenticated Call Control connection for a single call.
   * The factory serializes token fetch + handshake pairs.
   */
  private async openCallConnection(
    destination: string,
  ): Promise<CallControlConnection> {
    if (this.stopped) throw new ThreeCxError('Client 3CX fermato.');

    const connection = await this.connectionFactory.open();
    this.callConnections.add(connection);

    const session: CallSession = {
      id: this.nextCallSessionId++,
      connection,
      destination,
      extension: this.config.extension,
      pollId: 0,
      seenParticipants: false,
      hadTargetLeg: false,
      ended: false,
    };
    this.callSessions.set(connection, session);

    connection.on('message', (data) => this.handleCallEvent(session, data));

    const timer = setTimeout(() => {
      this.closeCallConnection(connection);
    }, CALL_SOCKET_TTL_MS);
    timer.unref();

    connection.once('close', (code, reason) => {
      clearTimeout(timer);
      this.callConnections.delete(connection);

      const current = this.callSessions.get(connection);
      if (current && !current.ended && current.seenParticipants) {
        this.finishCallSession(current, null);
      }
      this.callSessions.delete(connection);

      this.emit(
        'client-close',
        `WebSocket chiamata 3CX chiuso (${code}${
          reason.length ? `: ${reason.toString()}` : ''
        })`,
      );
      this.emit('status', this.getStatus());
    });

    this.wireConnectionErrors(connection);
    this.emit('status', this.getStatus());
    return connection;
  }

  private ensureListenerConnection(): Promise<CallControlConnection> {
    if (this.listener?.isOpen) return Promise.resolve(this.listener);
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

  private async connectListener(): Promise<CallControlConnection> {
    this.clearListenerReconnect();
    this.closeListener();

    const connection = await this.connectionFactory.open();
    this.listener = connection;
    this.listenerReconnectAttempts = 0;
    this.lastError = null;

    connection.on('message', (data) => {
      this.handleMessage(data);
      this.handleListenerMessage(data);
    });
    connection.on('close', (code, reason) =>
      this.handleListenerClose(connection, code, reason),
    );
    this.wireConnectionErrors(connection);

    this.emit('status', this.getStatus());
    void this.extensions.refresh(true);
    return connection;
  }

  private wireConnectionErrors(connection: CallControlConnection): void {
    connection.on('error', (error) => {
      this.lastError = error.message;
      this.emit('client-error', error);
      this.emit('status', this.getStatus());
    });
  }

  private handleListenerMessage(raw: RawData): void {
    const packet = parseListenerPacket(raw);
    if (!packet) return;

    if (packet.eventType === 4 && packet.attachedData) {
      this.handleListenerResponse(packet.attachedData);
      return;
    }

    const participant = parseParticipantEntity(packet.entity);
    if (!participant) return;

    if (packet.eventType === 1) {
      this.incoming.handleParticipantRemoved(
        participant.sourceDn,
        participant.participantId,
      );
      return;
    }

    if (packet.eventType === 0) {
      this.incoming.handleParticipantUpserted(
        participant.sourceDn,
        participant.participantId,
      );
    }
  }

  private handleListenerResponse(data: Record<string, unknown>): void {
    // Command responses are settled by the connection's request registry.
    if (this.listener?.handleResponse(data)) return;

    // Incoming/routed participant responses are owned by the manager.
    this.incoming.handleResponse(data);
  }

  private handleListenerClose(
    connection: CallControlConnection,
    code: number,
    reason: Buffer,
  ): void {
    if (this.listener !== connection) return;
    this.listener = null;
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
      this.ensureListenerConnection().catch((error: unknown) => {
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

  private closeListener(): void {
    const connection = this.listener;
    this.listener = null;
    if (!connection) return;
    connection.close('listener shutdown');
  }

  private startCallPolling(session: CallSession): void {
    if (session.ended || session.pollTimer) return;

    const poll = () => {
      if (session.ended || !session.connection.isOpen) return;
      session.connection.send(
        '/callcontrol',
        undefined,
        `call-${session.id}-${++session.pollId}`,
      );
    };

    poll();
    session.pollTimer = setInterval(poll, 1_000);
    session.pollTimer.unref();
  }

  private handleCallEvent(session: CallSession, raw: RawData): void {
    const data = parseCallEventData(raw);
    if (!data) return;

    if (isPollResponse(data, session.id)) {
      if (!Array.isArray(data.Response)) return;
      this.updateCallState(
        session,
        extractDnParticipants(data.Response, session.extension),
      );
      return;
    }

    if (data.Path !== `/callcontrol/${session.extension}/makecall`) return;

    const result = extractMakeCallResult(data.Response);
    if (!result) return;

    applyMakeCallResult(session, result);
  }

  private updateCallState(session: CallSession, all: CallParticipant[]): void {
    const transition = applyOutgoingParticipants(session, all);
    if (!transition) return;

    if (transition.type === 'ended') {
      this.finishCallSession(session, transition.participant);
      return;
    }

    this.callJournal.phase(session.journalId, transition.phase);
    this.emit(
      'call-state',
      createCallState({
        phase: transition.phase,
        direction: 'outgoing',
        destination: session.destination,
        extension: session.extension,
        callId: session.callId,
        participantId: transition.subject?.id,
        status: transition.subject?.status,
      }),
    );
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

    // Finalize before broadcasting `ended` so the workspace's immediate
    // history refresh already sees the real call.
    this.callJournal.end(session.journalId);

    this.emit(
      'call-state',
      createCallState({
        phase: 'ended',
        direction: 'outgoing',
        destination: session.destination,
        extension: session.extension,
        callId: session.callId,
        participantId: participant?.id,
        status: participant?.status,
      }),
    );

    const timer = setTimeout(
      () => this.closeCallConnection(session.connection),
      3_000,
    );
    timer.unref();
  }

  private handleMessage(raw: RawData): void {
    try {
      const message: unknown = JSON.parse(raw.toString());
      this.emit('event', message);
    } catch {
      this.emit('event', { raw: raw.toString() });
    }
  }

  private closeCallConnection(connection: CallControlConnection): void {
    this.callConnections.delete(connection);

    const session = this.callSessions.get(connection);
    if (session?.pollTimer) clearInterval(session.pollTimer);
    this.callSessions.delete(connection);

    connection.close('call connection released');
  }
}

