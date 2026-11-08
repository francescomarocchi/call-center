import type { WebSocket } from 'ws';
import type { AppConfig } from '../config.js';
import type { ThreeCxClient } from '../threecx.js';

export interface CommandHandlerOptions {
  client: ThreeCxClient;
  config: AppConfig;
  /** Transport callback; the HTTP/WS adapter owns the actual socket. */
  send: (socket: WebSocket, payload: unknown) => void;
}

/**
 * Translates the dialer's small JSON protocol into 3CX Call Control commands.
 *
 * The handler is transport-agnostic apart from the `send` callback, so the WS
 * adapter in `index.ts` only wires sockets and broadcasting.
 */
export function createCommandHandler({
  client,
  config,
  send,
}: CommandHandlerOptions): (socket: WebSocket, raw: string) => Promise<void> {
  return async function handleCommand(socket, raw) {
    let message: Record<string, unknown>;
    try {
      const parsed: unknown = JSON.parse(raw);
      if (!parsed || typeof parsed !== 'object') throw new Error('payload non valido');
      message = parsed as Record<string, unknown>;
    } catch {
      send(socket, {
        type: 'call-result',
        ok: false,
        error: 'Comando non valido: invia un oggetto JSON.',
      });
      return;
    }

    const requestId = readString(message.requestId, message.RequestID);
    const action = readString(message.type, message.action);

    if (action === 'hangup') {
      console.log('[ws] hangup chiamata attiva');

      try {
        const result = await client.hangup();
        send(socket, {
          type: 'hangup-result',
          requestId,
          ok: true,
          result: result ?? null,
        });
      } catch (error) {
        const text = error instanceof Error ? error.message : 'Errore sconosciuto.';
        console.error('[ws] chiusura chiamata fallita:', text);
        send(socket, {
          type: 'hangup-result',
          requestId,
          ok: false,
          error: text,
        });
      }
      return;
    }

    if (action === 'divert-call') {
      const participantId = Number(message.participantId);
      const destination = normalizeDestination(message.destination);

      if (!Number.isInteger(participantId) || participantId <= 0) {
        send(socket, {
          type: 'divert-result',
          requestId,
          ok: false,
          error: 'ID partecipante non valido.',
        });
        return;
      }

      // Use the discovered internals (not only the configured fallback) so the
      // server accepts every target the dialer actually offers.
      const targets = client.getAvailableTargets();
      if (!destination || !targets.includes(destination)) {
        send(socket, {
          type: 'divert-result',
          requestId,
          participantId,
          destination: destination ?? null,
          ok: false,
          error: `Interno non valido. Valori ammessi: ${targets.join(', ')}.`,
        });
        return;
      }

      console.log(`[ws] routeto participant ${participantId} -> ${destination}`);

      try {
        const result = await client.divertIncomingCall(participantId, destination);
        send(socket, {
          type: 'divert-result',
          requestId,
          ok: true,
          participantId,
          destination,
          result: result ?? null,
        });
      } catch (error) {
        const text = error instanceof Error ? error.message : 'Errore sconosciuto.';
        console.error('[ws] inoltro chiamata fallito:', text);
        send(socket, {
          type: 'divert-result',
          requestId,
          ok: false,
          participantId,
          destination,
          error: text,
        });
      }
      return;
    }

    if (action !== 'makecall') {
      send(socket, {
        type: 'call-result',
        requestId,
        ok: false,
        error: `Comando non supportato: ${action ?? '(mancante)'}.`,
      });
      return;
    }

    const destination = normalizeDestination(message.destination);
    if (!destination) {
      send(socket, {
        type: 'call-result',
        requestId,
        ok: false,
        error: 'Numero non valido: usa da 1 a 32 caratteri tra cifre, +, * e #.',
      });
      return;
    }

    console.log(`[ws] makecall ${config.extension} -> ${destination}`);

    try {
      const result = await client.makeCall(destination);
      send(socket, {
        type: 'call-result',
        requestId,
        ok: true,
        destination,
        extension: config.extension,
        result: result ?? null,
      });
    } catch (error) {
      const message = error instanceof Error ? error.message : 'Errore sconosciuto.';
      console.error('[ws] makecall fallita:', message);
      send(socket, {
        type: 'call-result',
        requestId,
        ok: false,
        destination,
        error: message,
      });
    }
  };
}

function readString(...values: unknown[]): string | undefined {
  for (const value of values) {
    if (typeof value === 'string' && value.trim()) return value.trim();
  }
  return undefined;
}

export function normalizeDestination(value: unknown): string | null {
  if (typeof value !== 'string') return null;
  const normalized = value.replace(/[\s().-]/g, '').trim();
  if (!/^\+?[0-9*#]{1,32}$/.test(normalized)) return null;
  return normalized;
}
