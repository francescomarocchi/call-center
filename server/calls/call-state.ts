import type { CallParticipant } from '../callcontrol/wire.js';
import { isActiveStatus, isInternalCandidate } from './participants.js';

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

export interface CallStateInput {
  phase: CallPhase;
  direction: 'incoming' | 'outgoing';
  destination: string;
  extension: string;
  callId?: number | null;
  participantId?: number | null;
  status?: string | null;
}

/** Simple factory so every emitted state has the same shape/timestamp rules. */
export function createCallState(input: CallStateInput): CallState {
  return {
    phase: input.phase,
    direction: input.direction,
    destination: input.destination,
    extension: input.extension,
    callId: input.callId ?? null,
    participantId: input.participantId ?? null,
    status: input.status ?? null,
    at: new Date().toISOString(),
  };
}

export type OutgoingPhase = 'ringing' | 'dialing' | 'active';

export interface OutgoingSnapshot {
  callId: number | undefined;
  participants: CallParticipant[];
  internal: CallParticipant | undefined;
  target: CallParticipant | undefined;
  active: boolean;
  phase: OutgoingPhase;
}

/**
 * Groups the participants of a DN into one call.
 *
 * When the call id is not known yet (the first `makecall` poll can return an
 * empty result), the newest participant determines the call to follow.
 */
export function selectCallParticipants(
  all: CallParticipant[],
  callId: number | undefined,
): { callId: number | undefined; participants: CallParticipant[] } {
  if (callId !== undefined) {
    return {
      callId,
      participants: all.filter((participant) => participant.callid === callId),
    };
  }

  if (all.length === 0) return { callId, participants: [] };

  const latest = all.reduce((current, participant) =>
    (participant.id ?? 0) > (current.id ?? 0) ? participant : current,
  );
  const nextCallId = typeof latest.callid === 'number' ? latest.callid : undefined;

  return {
    callId: nextCallId,
    participants:
      nextCallId === undefined
        ? all
        : all.filter((participant) => participant.callid === nextCallId),
  };
}

/**
 * Turns a fresh participant list into the outgoing call state.
 *
 * `active` means the call is up on the operator's side (`Connected`/hold).
 * When no leg is connected yet, the presence of a remote/ringing leg separates
 * `dialing` from `ringing`.
 */
export function deriveOutgoingSnapshot(
  all: CallParticipant[],
  callId: number | undefined,
): OutgoingSnapshot {
  const selected = selectCallParticipants(all, callId);
  const internalCandidates = selected.participants.filter(isInternalCandidate);
  const internal =
    internalCandidates.find((participant) => isActiveStatus(participant.status)) ??
    internalCandidates[0];
  const target = selected.participants.find(
    (participant) =>
      (typeof participant.legid === 'number' && participant.legid > 1) ||
      Boolean(participant.party_dn),
  );
  const active = selected.participants.some((participant) =>
    isActiveStatus(participant.status),
  );

  return {
    callId: selected.callId,
    participants: selected.participants,
    internal,
    target,
    active,
    phase: active ? 'active' : target ? 'dialing' : 'ringing',
  };
}
