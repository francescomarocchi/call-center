import cors from 'cors';
import express from 'express';
import { WebSocket, WebSocketServer } from 'ws';
import { config } from './config.js';
import {
  PromptManager,
  PromptValidationError,
} from './prompts/prompt-manager.js';
import { ThreeCxClient } from './threecx.js';
import { createCommandHandler } from './ws/commands.js';
import { createPromptCommandHandler } from './ws/prompts.js';

const app = express();
const client = new ThreeCxClient(config);
const handleCommand = createCommandHandler({
  client,
  config,
  send: (socket, payload) => sendJson(socket, payload),
});

/**
 * External systems (typically the PBX) call `POST /api/prompts`. The request
 * stays open while the prompt is forwarded over `/ws` to every operator
 * workstation, and is resolved with the first valid answer.
 */
const prompts = new PromptManager({
  broadcast: (payload) => broadcast(payload),
  defaultTimeoutMs: config.promptTimeoutMs,
  maxTimeoutMs: config.promptMaxTimeoutMs,
});
const handlePromptCommand = createPromptCommandHandler({
  prompts,
  send: (socket, payload) => sendJson(socket, payload),
});

let lastStatusKey = '';

client.on('status', (status: ReturnType<ThreeCxClient['getStatus']>) => {
  const key = `${status.connected}:${status.lastError ?? ''}`;
  if (key !== lastStatusKey) {
    lastStatusKey = key;
    console.log(
      `[3cx] ${status.connected ? 'connesso' : 'non connesso'}${status.lastError ? ` — ${status.lastError}` : ''}`,
    );
  }
  broadcast({ type: 'status', status });
});

client.on('client-error', (error: unknown) => {
  console.error('[3cx] errore:', error instanceof Error ? error.message : error);
});

client.on('client-close', (message: string) => {
  console.warn('[3cx]', message);
});

// Keep the raw packets in the log: they are what you need to build the
// incoming-call routing later (participant IDs, call states, entity paths).
client.on('event', (event: unknown) => {
  console.log('[3cx] evento:', JSON.stringify(event));
});

client.on('call-state', (state: unknown) => {
  console.log('[3cx] stato chiamata:', JSON.stringify(state));
  broadcast({ type: 'call-state', state });
});

client.on('incoming-call', (call: unknown) => {
  console.log('[3cx] chiamata in ingresso:', JSON.stringify(call));
  broadcast({ type: 'incoming-call', call });
});

client.on('incoming-call-ended', (payload: unknown) => {
  console.log('[3cx] chiamata in ingresso terminata:', JSON.stringify(payload));
  broadcast({ type: 'incoming-call-ended', ...(payload as Record<string, unknown>) });
});

client.on('extensions', (targets: unknown) => {
  console.log('[3cx] interni disponibili:', JSON.stringify(targets));
});

app.disable('x-powered-by');

app.use(
  cors({
    origin(origin, callback) {
      if (isOriginAllowed(origin)) {
        callback(null, true);
        return;
      }
      callback(new Error(`Origine non consentita: ${origin}`));
    },
    methods: ['GET', 'POST', 'OPTIONS'],
    allowedHeaders: ['Content-Type', 'Accept'],
    maxAge: 86_400,
  }),
);
app.use(express.json({ limit: '16kb' }));

app.get('/health', (_request, response) => {
  response.json({ ok: true, uptime: process.uptime() });
});

app.get('/api/status', (_request, response) => {
  // Status is intentionally passive. Opening/refreshing a 3CX socket here
  // invalidates the token used by an active call, so only /makecall opens
  // Call Control sockets.
  response.json(client.getStatus());
});

app.get('/api/extensions', async (_request, response) => {
  response.json({ targets: await client.refreshAvailableTargets(true) });
});

/**
 * Call history for the customer in an open case, read from 3CX XAPI.
 * The response shape is stable so the workspace does not depend on OData.
 */
app.get('/api/calls/history', async (request, response) => {
  const phone =
    typeof request.query.phone === 'string' ? request.query.phone.trim() : '';

  if (!phone) {
    response
      .status(400)
      .json({ ok: false, error: 'Parametro phone mancante.' });
    return;
  }

  response.set('Cache-Control', 'no-store');
  response.json(
    await client.getCallHistory(phone, undefined, request.query.refresh === '1'),
  );
});

/**
 * Externally triggered operator prompt.
 *
 * The POST is intentionally long-lived: it resolves when an operator answers
 * the popup, or with `408` after `timeoutMs`. Because the browser already keeps
 * a `/ws` connection open, no extra protocol or server-to-browser push channel
 * is needed.
 *
 * Example (incoming PBX call -> choose the internal that should answer):
 *
 *   POST /api/prompts
 *   {
 *     "title": "Chiamata in ingresso",
 *     "question": "Da +393466932939. A quale interno inoltro?",
 *     "options": ["201", "202"],
 *     "timeoutMs": 30000,
 *     "meta": { "callId": 42, "caller": "+393466932939" }
 *   }
 *
 * When `options` is omitted, the discovered PBX internals are used.
 */
app.post('/api/prompts', async (request, response) => {
  try {
    if (!isPromptRequestAuthorized(request)) {
      response
        .status(401)
        .json({ ok: false, error: 'Token della richiesta non valido.' });
      return;
    }

    if (wss.clients.size === 0) {
      response.status(503).json({
        ok: false,
        error: 'Nessuna postazione operatore connessa al WebSocket.',
      });
      return;
    }

    const body = isRecord(request.body) ? request.body : {};
    const options =
      body.options === undefined
        ? await resolvePromptOptions()
        : body.options;

    const { prompt, result } = prompts.request({
      title: typeof body.title === 'string' ? body.title : undefined,
      question: typeof body.question === 'string' ? body.question : undefined,
      options,
      allowCustom: body.allowCustom === true,
      timeoutMs: readNumber(body.timeoutMs),
      meta: isRecord(body.meta) ? body.meta : undefined,
    });

    // If the PBX/external caller gives up, close the popup instead of making
    // the operator answer a request nobody is waiting for anymore.
    const cancelOnDisconnect = () => {
      if (!response.writableEnded) {
        prompts.cancel(prompt.requestId, 'caller-disconnected');
      }
    };
    response.once('close', cancelOnDisconnect);

    console.log(
      `[prompt] ${prompt.requestId} inviato — opzioni: ${prompt.options
        .map((option) => option.value)
        .join(', ') || '(testo libero)'}`,
    );

    const resolution = await result;
    response.off('close', cancelOnDisconnect);

    if (resolution.status === 'answered') {
      response.json({
        ok: true,
        requestId: resolution.requestId,
        answer: resolution.answer,
        status: resolution.status,
        at: resolution.at,
        latencyMs: resolution.latencyMs,
      });
      return;
    }

    if (resolution.status === 'timeout') {
      response.status(408).json({
        ok: false,
        requestId: resolution.requestId,
        status: resolution.status,
        error: 'Nessuna risposta dall’operatore entro il tempo previsto.',
      });
      return;
    }

    response.status(503).json({
      ok: false,
      requestId: resolution.requestId,
      status: resolution.status,
      reason: resolution.reason,
      error: 'Richiesta annullata dal server.',
    });
  } catch (error) {
    if (error instanceof PromptValidationError) {
      response.status(400).json({ ok: false, error: error.message });
      return;
    }

    const message =
      error instanceof Error ? error.message : 'Errore sconosciuto.';
    console.error('[prompt] errore:', message);
    response.status(500).json({ ok: false, error: 'Errore interno del servizio.' });
  }
});

app.use((_request, response) => {
  response.status(404).json({ ok: false, error: 'Endpoint non trovato.' });
});

app.use(
  (
    error: Error,
    _request: express.Request,
    response: express.Response,
    _next: express.NextFunction,
  ) => {
    console.error('[http] errore:', error.message);
    response.status(500).json({ ok: false, error: 'Errore interno del servizio.' });
  },
);

const server = app.listen(config.port, () => {
  console.log(`[api] in ascolto su http://localhost:${config.port}`);
  console.log(`[ws] comandi chiamata su ws://localhost:${config.port}/ws`);
  console.log(`[api] PBX ${config.pbxHost}, interno ${config.extension}`);
  // Validate credentials, then keep a persistent socket for incoming calls.
  void client
    .prime()
    .catch((error: unknown) => {
      console.warn(
        '[3cx] verifica credenziali iniziale non riuscita:',
        error instanceof Error ? error.message : error,
      );
    })
    .finally(() => {
      client.startIncomingListener();
    });
});

/**
 * Browser -> BFF WebSocket.
 *
 * The browser cannot open the 3CX socket directly (custom Authorization
 * headers are not allowed and the client secret must stay server-side), so it
 * sends a small JSON command here. The BFF forwards the command to 3CX over
 * its authenticated `/callcontrol/ws` socket, using the same wire format as
 * the working `3cx.js` script.
 *
 * Request:  { "type": "makecall", "requestId": "...", "destination": "+39..." }
 * Response: { "type": "call-result", "requestId": "...", "ok": true, ... }
 */
const wss = new WebSocketServer({
  server,
  path: '/ws',
  maxPayload: 16 * 1024,
});

wss.on('error', (error) => {
  console.error('[ws] errore server:', error.message);
});

wss.on('connection', (socket, request) => {
  const origin = request.headers.origin;
  if (!isOriginAllowed(origin)) {
    socket.close(1008, 'Origin non consentita');
    return;
  }

  console.log(`[ws] client connesso${origin ? ` da ${origin}` : ''}`);
  sendJson(socket, { type: 'status', status: client.getStatus() });
  for (const call of client.getIncomingCalls()) {
    sendJson(socket, { type: 'incoming-call', call });
  }
  // A refreshed/reopened workstation must still see unanswered prompts.
  for (const prompt of prompts.getPending()) {
    sendJson(socket, { type: 'operator-prompt', prompt });
  }

  socket.on('message', (raw) => {
    const text = raw.toString();
    if (handlePromptCommand(socket, text)) return;
    void handleCommand(socket, text);
  });

  socket.on('close', () => {
    console.log('[ws] client disconnesso');
  });

  socket.on('error', (error) => {
    console.error('[ws] errore client:', error.message);
  });
});

function broadcast(payload: unknown): void {
  for (const socket of wss.clients) sendJson(socket, payload);
}

function sendJson(socket: WebSocket, payload: unknown): void {
  if (socket.readyState === WebSocket.OPEN) socket.send(JSON.stringify(payload));
}

function isOriginAllowed(origin: string | undefined): boolean {
  if (!origin) return true;
  if (config.corsOrigins.includes('*') || config.corsOrigins.includes(origin)) {
    return true;
  }

  // During local development the same page can be opened as localhost,
  // 127.0.0.1 or [::1], on any port (Vite, a static server, `vite preview`,
  // etc.). The configured list only covers the exact origins written in .env,
  // which made `/api/status` and `/ws` fail when the browser used a different
  // loopback spelling or port.
  return isLoopbackOrigin(origin);
}

function isLoopbackOrigin(origin: string): boolean {
  let url: URL;
  try {
    url = new URL(origin);
  } catch {
    return false;
  }

  if (url.protocol !== 'http:' && url.protocol !== 'https:') return false;

  const host = url.hostname.toLowerCase();
  return host === 'localhost' || host === '127.0.0.1' || host === '::1' || host === '[::1]';
}

function isPromptRequestAuthorized(request: express.Request): boolean {
  const expected = config.promptApiToken;
  if (!expected) return true;

  const direct = request.get('x-api-token')?.trim();
  if (direct === expected) return true;

  const authorization = request.get('authorization')?.trim() ?? '';
  const bearer = authorization.toLowerCase().startsWith('bearer ')
    ? authorization.slice(7).trim()
    : '';
  return bearer === expected;
}

async function resolvePromptOptions(): Promise<string[]> {
  const cached = client.getAvailableTargets();
  if (cached.length > 0) return cached;

  try {
    const refreshed = await client.refreshAvailableTargets();
    if (refreshed.length > 0) return refreshed;
  } catch {
    // Fall through to the configured extension.
  }

  // Last resort: the operator's own extension, so a PBX webhook that omits
  // `options` still gets a usable popup instead of a 400.
  return config.extension ? [config.extension] : [];
}

function readNumber(value: unknown): number | undefined {
  if (typeof value === 'number' && Number.isFinite(value)) return value;
  if (typeof value === 'string' && value.trim()) {
    const parsed = Number(value);
    if (Number.isFinite(parsed)) return parsed;
  }
  return undefined;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
}

function shutdown(signal: string): void {
  console.log(`[api] ${signal} ricevuto, chiusura in corso…`);
  prompts.cancelAll('server-shutdown');
  client.stop();
  for (const socket of wss.clients) socket.close(1001, 'server shutdown');
  wss.close();
  server.close(() => process.exit(0));
  setTimeout(() => process.exit(1), 5_000).unref();
}

process.on('SIGINT', () => shutdown('SIGINT'));
process.on('SIGTERM', () => shutdown('SIGTERM'));

