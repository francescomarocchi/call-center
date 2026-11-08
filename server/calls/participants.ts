import type { CallParticipant } from '../callcontrol/wire.js';

/**
 * Party name 3CX puts on a `makecall` leg while it rings the caller's own
 * devices. The real destination replaces it once a device answers, so it must
 * not be treated as a real party DN.
 */
export const MAKECALL_PARTY = 'MakeCall';

/** The call is actually up (talking). `Hold`/`Held` are excluded on purpose. */
export function isTalkingStatus(status: unknown): boolean {
  return /connected|answered|talking|established/i.test(String(status ?? ''));
}

/** A held call is still an active call for the dialer's state machine. */
export function isActiveStatus(status: unknown): boolean {
  return isTalkingStatus(status) || /^(hold|held)$/i.test(String(status ?? ''));
}

/**
 * A participant that can represent the local extension rather than the remote
 * party. `makecall` legs can carry `party_dn: "MakeCall"`, and a registered
 * device leg is always local, hence the three alternatives.
 */
export function isInternalCandidate(participant: CallParticipant): boolean {
  return (
    participant.legid === 1 ||
    Boolean(participant.device_id) ||
    Boolean(
      participant.dn &&
        (!participant.party_dn || participant.party_dn === MAKECALL_PARTY),
    )
  );
}
