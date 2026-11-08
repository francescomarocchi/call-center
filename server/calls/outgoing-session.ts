import type { CallParticipant } from '../callcontrol/wire.js';
import {
  deriveOutgoingSnapshot,
  type CallPhase,
  type OutgoingPhase,
} from './call-state.js';

/** Mutable state owned by an outgoing call session. */
export interface OutgoingSessionState {
  callId?: number;
  internalParticipantId?: number;
  targetParticipantId?: number;
  seenParticipants: boolean;
  hadTargetLeg: boolean;
  lastPhase?: CallPhase;
}

export interface MakeCallResultTarget {
  callId?: number;
  participantId?: number;
  internalParticipantId?: number;
}

/** Applies the participant returned by `makecall` to the session identity. */
export function applyMakeCallResult(
  session: MakeCallResultTarget,
  result: CallParticipant,
): void {
  if (typeof result.callid === 'number') session.callId = result.callid;

  if (typeof result.id !== 'number') return;
  session.participantId = result.id;
  session.internalParticipantId = result.id;
}

export type OutgoingTransition =
  | { type: 'ended'; participant: CallParticipant | null }
  | { type: 'state'; phase: OutgoingPhase; subject: CallParticipant | undefined }
  | null;

/**
 * State transition for an outgoing call.
 *
 * `null` means "nothing changed", so the caller does not emit an event. This is
 * the only place that decides when a session ends or a new phase is published.
 */
export function applyOutgoingParticipants(
  state: OutgoingSessionState,
  all: CallParticipant[],
): OutgoingTransition {
  const snapshot = deriveOutgoingSnapshot(all, state.callId);
  if (snapshot.callId !== undefined) state.callId = snapshot.callId;

  const participants = snapshot.participants;
  if (participants.length === 0) {
    if (!state.seenParticipants) return null;
    return { type: 'ended', participant: null };
  }

  state.seenParticipants = true;

  if (snapshot.internal && typeof snapshot.internal.id === 'number') {
    state.internalParticipantId = snapshot.internal.id;
  }

  if (snapshot.target) {
    state.hadTargetLeg = true;
    if (typeof snapshot.target.id === 'number') {
      state.targetParticipantId = snapshot.target.id;
    }
  }

  // The destination leg disappeared: the target hung up (or the call failed).
  if (state.hadTargetLeg && !snapshot.target) {
    return { type: 'ended', participant: participants[0] ?? null };
  }

  if (snapshot.phase === state.lastPhase) return null;
  state.lastPhase = snapshot.phase;

  const subject =
    snapshot.active || snapshot.target
      ? (snapshot.target ?? participants[0])
      : participants[0];

  return { type: 'state', phase: snapshot.phase, subject };
}
