import { CallControlCommand } from '../callcontrol/command.js';
import type { CallControlConnection } from '../callcontrol/connection.js';
import { ThreeCxError } from '../callcontrol/errors.js';
import type { CallParticipant } from '../callcontrol/wire.js';
import type { AppConfig } from '../config.js';
import { createCallState, type CallState } from './call-state.js';
import type { HangupResolution } from './hangup.js';
import { uniqueIds } from './ids.js';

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

export interface RoutedCall {
  callId: number;
  destination: string;
  extension: string;
  resultParticipantId: number;
  participantIds: Set<number>;
  internalParticipantId?: number;
  refreshTimer?: NodeJS.Timeout;
}

export interface IncomingCallManagerOptions {
  config: AppConfig;
  getConnection: () => Promise<CallControlConnection>;
  getTargets: () => string[];
  emitCall: (call: IncomingCall) => void;
  emitCallEnded: (participantId: number) => void;
  emitState: (state: CallState) => void;
}

/**
 * Owns the incoming-call and routed-call state.
 *
 * The facade delegates participant events, response packets and the
 * divert/hangup flows here; this class has no knowledge of the WebSocket
 * envelope or of outgoing call sessions.
 */
export class IncomingCallManager {
  private readonly incomingCalls = new Map<number, IncomingCall>();
  private readonly incomingLookups = new Map<number, number>();
  private readonly routedParticipants = new Map<number, RoutedCall>();
  private requestCounter = 0;

  constructor(private readonly options: IncomingCallManagerOptions) {}

  getIncomingCalls(): IncomingCall[] {
    return [...this.incomingCalls.values()];
  }

  clear(): void {
    for (const call of this.routedParticipants.values()) {
      if (call.refreshTimer) clearTimeout(call.refreshTimer);
    }
    this.routedParticipants.clear();
    this.incomingCalls.clear();
    this.incomingLookups.clear();
  }

  private findRoutedByParticipant(
    participantId: number,
  ): RoutedCall | undefined {
    return [...this.routedParticipants.values()].find(
      (item) =>
        item.participantIds.has(participantId) ||
        item.resultParticipantId === participantId,
    );
  }

  private findRoutedByDn(sourceDn: string): RoutedCall | undefined {
    return [...this.routedParticipants.values()].find(
      (item) => item.extension === sourceDn,
    );
  }

  private findRoutedByCallId(callId: number): RoutedCall | undefined {
    return [...this.routedParticipants.values()].find(
      (item) => item.callId === callId,
    );
  }

  handleParticipantRemoved(sourceDn: string, participantId: number): void {
    // A routed incoming call ends when its internal leg (or the whole call)
    // disappears. Do not wait only for the external leg.
    const routed = this.findRoutedByParticipant(participantId);
    if (routed) {
      routed.participantIds.delete(participantId);
      this.scheduleRoutedRefresh(routed, participantId);
    } else {
      // A leg on the routed extension disappeared but we had not recorded its
      // id yet. Re-read after a short grace period: an answering leg can be
      // replaced while the conversation continues on another participant.
      const routedOnDn = this.findRoutedByDn(sourceDn);
      if (routedOnDn) this.scheduleRoutedRefresh(routedOnDn, participantId);
    }

    if (sourceDn !== this.options.config.appDn) return;
    this.endIncomingCall(participantId);
    this.incomingLookups.delete(participantId);
  }

  handleParticipantUpserted(sourceDn: string, participantId: number): void {
    // The routed internal leg may be answering/holding on the same participant.
    const routedOnDn = this.findRoutedByDn(sourceDn);
    if (routedOnDn) this.scheduleRoutedRefresh(routedOnDn, participantId);

    if (sourceDn !== this.options.config.appDn) return;

    // Refresh even if the call is already shown: the participant may stop
    // ringing (answered elsewhere, timeout, …) and the panel must close.
    const lastLookup = this.incomingLookups.get(participantId) ?? 0;
    if (Date.now() - lastLookup < 1_000) return;
    this.incomingLookups.set(participantId, Date.now());
    this.queryIncomingParticipant(sourceDn, participantId);
  }

  /** Handles the response packets that belong to incoming/routed state. */
  handleResponse(data: Record<string, unknown>): boolean {
    const requestId = typeof data.RequestID === 'string' ? data.RequestID : null;
    const path = typeof data.Path === 'string' ? data.Path : null;

    if (requestId?.startsWith('routed-get-') && Array.isArray(data.Response)) {
      const callId = Number(requestId.split('-')[2]);
      const routed = this.findRoutedByCallId(callId);
      if (routed) applyRoutedParticipants(routed, data.Response);
      return true;
    }

    if (!path) return false;

    const match = /^\/callcontrol\/([^/]+)\/participants\/(\d+)$/.exec(path);
    if (!match || match[1] !== this.options.config.appDn) return false;

    if (requestId?.startsWith('incoming-get-')) {
      this.incomingLookups.delete(Number(match[2]));
    }
    this.handleParticipantDetails(match[1], Number(match[2]), data.Response);
    return true;
  }

  async divert(participantId: number, destination: string): Promise<unknown> {
    const incoming = this.incomingCalls.get(participantId);
    if (!incoming) {
      throw new ThreeCxError(
        'La chiamata in ingresso non è più disponibile. Potrebbe essere già stata risposta o chiusa.',
      );
    }

    const connection = await this.options.getConnection();
    const path = `/callcontrol/${incoming.sourceDn}/participants/${participantId}/routeto`;

    const result = await new CallControlCommand(path, {
      destination,
      // 3CX requires a reason for the call history. This call is being
      // routed because its DID matched the configured inbound DID.
      reason: 'BasedOnDID',
      timeout: 60,
    }).execute(connection);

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
      this.options.emitState(
        createCallState({
          phase: 'active',
          direction: 'incoming',
          destination: routedCall.destination,
          extension: routedCall.extension,
          callId: routedCall.callId,
          participantId: routedCall.resultParticipantId,
          status: routed.status ?? 'Connected',
        }),
      );

      // The `result` is normally the external leg. Read the DN's participants
      // so we also know the real internal leg (the one to drop on hangup).
      this.queryRoutedParticipants(routedCall);
    }

    this.endIncomingCall(participantId);
    return result;
  }

  resolveIncomingHangup(): HangupResolution {
    const incoming = [...this.incomingCalls.values()][0];
    if (!incoming) return null;

    return {
      sourceDn: incoming.sourceDn,
      participantIds: [incoming.participantId],
      onDropped: () => this.endIncomingCall(incoming.participantId),
    };
  }

  async resolveRoutedHangup(): Promise<HangupResolution> {
    const call = [...this.routedParticipants.values()][0];
    if (!call) return null;

    if (call.internalParticipantId === undefined) {
      const ended = await this.refreshRoutedParticipants(call);
      if (ended) {
        this.finishRoutedCall(call, null);
        return 'ended';
      }
    }

    const participantIds = uniqueIds(
      call.internalParticipantId,
      ...call.participantIds,
      call.resultParticipantId,
    );
    if (participantIds.length === 0) return null;

    return {
      sourceDn: call.extension,
      participantIds,
      onDropped: (participantId) => this.finishRoutedCall(call, participantId),
    };
  }

  private endIncomingCall(participantId: number): void {
    if (!this.incomingCalls.has(participantId)) return;
    this.incomingCalls.delete(participantId);
    this.options.emitCallEnded(participantId);
  }

  private sendQuery(
    path: string,
    requestId: string,
    onError?: () => void,
  ): void {
    void this.options
      .getConnection()
      .then((connection) => connection.send(path, undefined, requestId))
      .catch(() => onError?.());
  }

  private queryIncomingParticipant(
    sourceDn: string,
    participantId: number,
  ): void {
    this.sendQuery(
      `/callcontrol/${sourceDn}/participants/${participantId}`,
      `incoming-get-${sourceDn}-${participantId}-${++this.requestCounter}`,
      () => this.incomingLookups.delete(participantId),
    );
  }

  private queryRoutedParticipants(call: RoutedCall): void {
    this.sendQuery(
      `/callcontrol/${call.extension}/participants`,
      `routed-get-${call.callId}-${++this.requestCounter}`,
    );
  }

  /** Returns true when no participant of the routed call remains. */
  private async refreshRoutedParticipants(call: RoutedCall): Promise<boolean> {
    try {
      const connection = await this.options.getConnection();
      const response = await new CallControlCommand(
        `/callcontrol/${call.extension}/participants`,
      ).execute(connection);
      if (!Array.isArray(response)) return false;
      applyRoutedParticipants(call, response);
      return call.participantIds.size === 0;
    } catch {
      // Keep the previous participant information as a fallback.
      return false;
    }
  }

  private scheduleRoutedRefresh(
    call: RoutedCall,
    participantId: number,
  ): void {
    if (call.refreshTimer) clearTimeout(call.refreshTimer);
    call.refreshTimer = setTimeout(() => {
      call.refreshTimer = undefined;
      void this.refreshRoutedParticipants(call).then((ended) => {
        if (ended) this.finishRoutedCall(call, participantId);
      });
    }, 500);
    call.refreshTimer.unref();
  }

  private finishRoutedCall(
    call: RoutedCall,
    participantId: number | null,
  ): void {
    if (call.refreshTimer) clearTimeout(call.refreshTimer);
    this.routedParticipants.delete(call.resultParticipantId);
    this.options.emitState(
      createCallState({
        phase: 'ended',
        direction: 'incoming',
        destination: call.destination,
        extension: call.extension,
        callId: call.callId,
        participantId,
        status: 'Ended',
      }),
    );
  }

  private handleParticipantDetails(
    sourceDn: string,
    participantId: number,
    rawResponse: unknown,
  ): void {
    if (sourceDn !== this.options.config.appDn) return;
    if (!rawResponse || typeof rawResponse !== 'object') return;

    const participant = rawResponse as CallParticipant;

    const did = normalizeDid(participant.party_did ?? '');
    if (this.options.config.incomingDid && did !== this.options.config.incomingDid) return;

    const status = String(participant.status ?? '');
    // A Route Point can answer the caller by itself: Ringing becomes Connected
    // while it waits for routing. Both states are still actionable via routeto.
    const routable = isRoutableStatus(status);

    if (!routable) {
      this.endIncomingCall(participantId);
      return;
    }

    const existing = this.incomingCalls.get(participantId);
    if (existing) {
      const previousStatus = existing.status;
      existing.status = status;
      if (typeof participant.callid === 'number') {
        existing.callId = participant.callid;
      }
      if (previousStatus !== status) {
        // Ringing → Connected happens automatically on the Route Point. Keep
        // the dialer's line indicator in sync.
        this.options.emitCall({ ...existing });
      }
      return;
    }

    const incoming: IncomingCall = {
      participantId,
      sourceDn,
      callId: participant.callid ?? 0,
      status,
      callerId: participant.party_caller_id ?? '',
      callerName:
        participant.party_caller_name ||
        participant.party_caller_id ||
        'Sconosciuto',
      did,
      targets: this.options.getTargets(),
      at: new Date().toISOString(),
    };

    this.incomingCalls.set(participantId, incoming);
    this.options.emitCall(incoming);
  }
}

function normalizeDid(value: string): string {
  return value.replace(/\D/g, '');
}

export function isRoutableStatus(status: string): boolean {
  // A Route Point can answer the caller by itself: Ringing becomes Connected
  // while it waits for routing. Both states are still actionable via routeto.
  return /^(ringing|connected|hold|held)$/i.test(status);
}

/** Pure routed-call participant update, used by the manager and tests. */
export function applyRoutedParticipants(
  call: RoutedCall,
  rawResponse: unknown,
): void {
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
