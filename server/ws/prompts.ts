import type { WebSocket } from 'ws';
import type { PromptManager } from '../prompts/prompt-manager.js';

export interface PromptCommandHandlerOptions {
  prompts: PromptManager;
  send: (socket: WebSocket, payload: unknown) => void;
}

/**
 * Handles the small browser -> BFF answer protocol.
 *
 * This is kept separate from `ws/commands.ts` (which talks to 3CX) so the
 * external-prompt feature stays an additive layer: `index.ts` offers each
 * message to this handler first and falls back to the existing command handler.
 *
 * Request:  { "type": "operator-prompt-answer", "requestId": "...", "value": "201" }
 * Response: { "type": "operator-prompt-result", "requestId": "...", "ok": true, "answer": "201" }
 */
export function createPromptCommandHandler({
  prompts,
  send,
}: PromptCommandHandlerOptions): (socket: WebSocket, raw: string) => boolean {
  return function handlePromptCommand(socket, raw) {
    let message: Record<string, unknown>;
    try {
      const parsed: unknown = JSON.parse(raw);
      if (!parsed || typeof parsed !== 'object') return false;
      message = parsed as Record<string, unknown>;
    } catch {
      return false;
    }

    if (message.type !== 'operator-prompt-answer') return false;

    const requestId =
      typeof message.requestId === 'string' ? message.requestId.trim() : '';
    if (!requestId) {
      send(socket, {
        type: 'operator-prompt-result',
        ok: false,
        error: 'requestId mancante.',
      });
      return true;
    }

    console.log(`[ws] risposta operatore per ${requestId}`);
    const outcome = prompts.answer(requestId, message.value);

    if (!outcome.ok) {
      send(socket, {
        type: 'operator-prompt-result',
        requestId,
        ok: false,
        error: outcome.error,
      });
      return true;
    }

    send(socket, {
      type: 'operator-prompt-result',
      requestId,
      ok: true,
      answer: outcome.answer,
    });
    return true;
  };
}
