import cors from 'cors';
import express from 'express';
import { WebSocket, WebSocketServer } from 'ws';
import { config } from './config.js';
import { ThreeCxClient } from './threecx.js';

const app = express();
const client = new ThreeCxClient(config);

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

app.get('/api/extensions', (_request, response) => {
  response.json({ targets: client.getAvailableTargets() });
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

  socket.on('message', (raw) => {
    void handleCommand(socket, raw.toString());
  });

  socket.on('close', () => {
    console.log('[ws] client disconnesso');
  });

  socket.on('error', (error) => {
    console.error('[ws] errore client:', error.message);
  });
});

async function handleCommand(socket: WebSocket, raw: string): Promise<void> {
  let message: Record<string, unknown>;
  try {
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object') throw new Error('payload non valido');
    message = parsed as Record<string, unknown>;
  } catch {
    sendJson(socket, {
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
      sendJson(socket, {
        type: 'hangup-result',
        requestId,
        ok: true,
        result: result ?? null,
      });
    } catch (error) {
      const text = error instanceof Error ? error.message : 'Errore sconosciuto.';
      console.error('[ws] chiusura chiamata fallita:', text);
      sendJson(socket, {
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
      sendJson(socket, {
        type: 'divert-result',
        requestId,
        ok: false,
        error: 'ID partecipante non valido.',
      });
      return;
    }

    if (!destination || !config.routeTargets.includes(destination)) {
      sendJson(socket, {
        type: 'divert-result',
        requestId,
        participantId,
        destination: destination ?? null,
        ok: false,
        error: `Interno non valido. Valori ammessi: ${config.routeTargets.join(', ')}.`,
      });
      return;
    }

    console.log(`[ws] routeto participant ${participantId} -> ${destination}`);

    try {
      const result = await client.divertIncomingCall(participantId, destination);
      sendJson(socket, {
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
      sendJson(socket, {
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
    sendJson(socket, {
      type: 'call-result',
      requestId,
      ok: false,
      error: `Comando non supportato: ${action ?? '(mancante)'}.`,
    });
    return;
  }

  const destination = normalizeDestination(message.destination);
  if (!destination) {
    sendJson(socket, {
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
    sendJson(socket, {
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
    sendJson(socket, {
      type: 'call-result',
      requestId,
      ok: false,
      destination,
      error: message,
    });
  }
}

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

function shutdown(signal: string): void {
  console.log(`[api] ${signal} ricevuto, chiusura in corso…`);
  client.stop();
  for (const socket of wss.clients) socket.close(1001, 'server shutdown');
  wss.close();
  server.close(() => process.exit(0));
  setTimeout(() => process.exit(1), 5_000).unref();
}

process.on('SIGINT', () => shutdown('SIGINT'));
process.on('SIGTERM', () => shutdown('SIGTERM'));

function readString(...values: unknown[]): string | undefined {
  for (const value of values) {
    if (typeof value === 'string' && value.trim()) return value.trim();
  }
  return undefined;
}

function normalizeDestination(value: unknown): string | null {
  if (typeof value !== 'string') return null;
  const normalized = value.replace(/[\s().-]/g, '').trim();
  if (!/^\+?[0-9*#]{1,32}$/.test(normalized)) return null;
  return normalized;
}
