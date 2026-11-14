import type { CallControlConnection } from '../callcontrol/connection.js';
import type { CallPhase } from './call-state.js';

/** Runtime state of a single outgoing call (one dedicated socket). */
export interface CallSession {
  id: number;
  connection: CallControlConnection;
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
  lastPhase?: CallPhase;
  ended: boolean;
  /** Local Call Control journal entry for this real call. */
  journalId?: string;
}
