import type { RawData } from 'ws';
import type { CallParticipant } from './wire.js';

export interface ListenerPacket {
  eventType?: number;
  entity: string | null;
  attachedData?: Record<string, unknown>;
}

export interface ParticipantEntity {
  sourceDn: string;
  participantId: number;
}

export interface CallEventData extends Record<string, unknown> {
  RequestID?: unknown;
  Path?: unknown;
  Response?: unknown;
}

/** Parses the `event` envelope of a listener push packet. */
export function parseListenerPacket(raw: RawData): ListenerPacket | null {
  try {
    const message = JSON.parse(raw.toString()) as {
      event?: {
        event_type?: number;
        entity?: unknown;
        attached_data?: unknown;
      };
    };
    const event = message.event;
    if (!event) return null;

    return {
      eventType: event.event_type,
      entity: typeof event.entity === 'string' ? event.entity : null,
      attachedData:
        event.attached_data && typeof event.attached_data === 'object'
          ? (event.attached_data as Record<string, unknown>)
          : undefined,
    };
  } catch {
    return null;
  }
}

/** Parses `/callcontrol/{dn}/participants/{id}` entity paths. */
export function parseParticipantEntity(
  entity: string | null,
): ParticipantEntity | null {
  if (!entity) return null;

  const match = /^\/callcontrol\/([^/]+)\/participants\/(\d+)$/.exec(entity);
  if (!match) return null;

  const participantId = Number(match[2]);
  if (!Number.isFinite(participantId)) return null;

  return { sourceDn: match[1], participantId };
}

/** Parses the `attached_data` of a per-call command response. */
export function parseCallEventData(raw: RawData): CallEventData | null {
  try {
    const message = JSON.parse(raw.toString()) as {
      event?: { attached_data?: unknown };
    };
    const data = message.event?.attached_data;
    if (!data || typeof data !== 'object') return null;
    return data as CallEventData;
  } catch {
    return null;
  }
}

/** True when a packet is the reply to the session's periodic poll. */
export function isPollResponse(
  data: Record<string, unknown>,
  sessionId: number,
): boolean {
  return (
    typeof data.RequestID === 'string' &&
    data.RequestID.startsWith(`call-${sessionId}-`)
  );
}

/** Extracts the participant returned by a `makecall` command. */
export function extractMakeCallResult(
  value: unknown,
): CallParticipant | null {
  if (!value || typeof value !== 'object') return null;
  const result = (value as { result?: unknown }).result;
  return result && typeof result === 'object'
    ? (result as CallParticipant)
    : null;
}
