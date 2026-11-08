/**
 * Wire types of the 3CX Call Control API.
 *
 * Field names are spelled exactly as they appear on the wire so these
 * interfaces can be used to parse response bodies directly.
 */

export interface TokenPayload {
  access_token?: string;
  expires_in?: number;
}

/**
 * One call leg, as returned by `/callcontrol/{dn}/participants/{id}`.
 * Every field is optional because the PBX omits some of them depending on
 * the call state and the endpoint used.
 */
export interface CallParticipant {
  id?: number;
  callid?: number;
  legid?: number;
  status?: string;
  party_dn?: string;
  party_did?: string;
  party_caller_id?: string;
  party_caller_name?: string;
  device_id?: string;
  dn?: string;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return Boolean(value) && typeof value === 'object';
}

function isParticipant(value: unknown): value is CallParticipant {
  return isRecord(value);
}

/**
 * Extracts every participant of one DN from a `GET /callcontrol` response.
 *
 * The response is `[{ dn, participants: [...] }, ...]`; this helper keeps the
 * parsing out of the socket handlers and is covered by unit tests.
 */
export function extractDnParticipants(
  value: unknown,
  extension: string,
): CallParticipant[] {
  if (!Array.isArray(value)) return [];

  return value.flatMap((entry) => {
    if (!isRecord(entry)) return [];
    if (entry.dn !== extension || !Array.isArray(entry.participants)) return [];
    return entry.participants.filter(isParticipant);
  });
}
