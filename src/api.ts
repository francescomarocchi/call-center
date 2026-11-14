export interface MakeCallResult {
  ok: true;
  destination: string;
  extension: string;
  result?: unknown;
}

export interface PbxStatus {
  connected: boolean;
  authenticated: boolean;
  extension: string;
  pbxHost: string;
  lastError: string | null;
  pendingRequests: number;
}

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

export interface IncomingCall {
  participantId: number;
  sourceDn: string;
  callId: number;
  status: string;
  callerId: string;
  callerName: string;
  did: string;
  targets: string[];
  at: string;
}

export type IncomingCallEvent =
  | { type: 'incoming'; call: IncomingCall }
  | { type: 'ended'; participantId: number };

export interface OperatorPromptOption {
  value: string;
  label: string;
}

/** Question pushed by the BFF and answered from the operator workspace. */
export interface OperatorPrompt {
  requestId: string;
  title: string;
  question: string;
  options: OperatorPromptOption[];
  allowCustom: boolean;
  createdAt: string;
  expiresAt: string;
  meta?: Record<string, unknown>;
}

export type OperatorPromptEvent =
  | { type: 'prompt'; prompt: OperatorPrompt }
  | { type: 'closed'; requestId: string; reason: string };

export class ApiError extends Error {
  readonly status?: number;

  constructor(message: string, status?: number) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

function endpoint(baseUrl: string | undefined, path: string): string {
  const base = (baseUrl ?? '').trim().replace(/\/+$/, '');
  return `${base}${path}`;
}

function websocketEndpoint(baseUrl: string | undefined): string {
  const base = (baseUrl ?? '').trim();
  if (!base) {
    if (typeof location === 'undefined') {
      throw new ApiError('Impossibile determinare l’indirizzo del servizio chiamate.');
    }
    const protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
    return `${protocol}//${location.host}/ws`;
  }

  let url: URL;
  try {
    url = new URL(base);
  } catch {
    throw new ApiError(`Indirizzo del servizio non valido: ${base}`);
  }

  url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
  url.pathname = `${url.pathname.replace(/\/+$/, '')}/ws`;
  url.search = '';
  url.hash = '';
  return url.toString();
}

function errorMessage(payload: unknown, fallback: string): string {
  if (payload && typeof payload === 'object' && 'error' in payload) {
    const value = (payload as { error?: unknown }).error;
    if (typeof value === 'string' && value.trim()) return value;
  }
  return fallback;
}

/** Removes separators that users commonly type (spaces, dots, dashes, parentheses). */
export function normalizeDestination(value: string): string {
  return value.replace(/[\s().-]/g, '').trim();
}

export async function fetchStatus(
  baseUrl: string | undefined,
  signal?: AbortSignal,
): Promise<PbxStatus> {
  let response: Response;
  try {
    response = await fetch(endpoint(baseUrl, '/api/status'), {
      method: 'GET',
      headers: { Accept: 'application/json' },
      signal,
    });
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error;
    throw new ApiError('Servizio chiamate non raggiungibile.');
  }

  const payload: unknown = await response.json().catch(() => null);
  if (!response.ok) {
    throw new ApiError(
      errorMessage(payload, `Il servizio ha risposto con stato ${response.status}.`),
      response.status,
    );
  }
  return payload as PbxStatus;
}

interface CallResultMessage {
  type?: string;
  requestId?: string;
  ok?: boolean;
  destination?: string;
  extension?: string;
  result?: unknown;
  error?: string;
  state?: CallState;
  call?: IncomingCall;
  participantId?: number;
  prompt?: OperatorPrompt;
  reason?: string;
  answer?: string;
}

interface PendingCall {
  resolve: (result: MakeCallResult) => void;
  reject: (error: Error) => void;
}

const CALL_TIMEOUT_MS = 20_000;
const CONNECT_TIMEOUT_MS = 10_000;

let callSocket: WebSocket | null = null;
let callSocketUrl: string | null = null;
let callSocketReady: Promise<WebSocket> | null = null;
let reconnectTimer: ReturnType<typeof setTimeout> | null = null;
let reconnectAttempts = 0;
const pendingCalls = new Map<string, PendingCall>();
const callStateListeners = new Set<(state: CallState) => void>();
const incomingCallListeners = new Set<(event: IncomingCallEvent) => void>();
const operatorPromptListeners = new Set<(event: OperatorPromptEvent) => void>();

interface PendingPromptAnswer {
  resolve: (answer: string) => void;
  reject: (error: Error) => void;
}

interface PendingDivert {
  resolve: (result: { participantId: number; destination: string }) => void;
  reject: (error: Error) => void;
}

interface PendingHangup {
  resolve: () => void;
  reject: (error: Error) => void;
}

const pendingDiverts = new Map<string, PendingDivert>();
const pendingHangups = new Map<string, PendingHangup>();
const pendingPromptAnswers = new Map<string, PendingPromptAnswer>();

/**
 * Listens for real call-state updates sent by the BFF while a call progresses
 * (`ringing` → `dialing` → `active` → `ended`).
 */
export function subscribeCallState(
  baseUrl: string | undefined,
  listener: (state: CallState) => void,
): () => void {
  callStateListeners.add(listener);

  // The same BFF socket is used for commands and state updates. Opening it here
  // means the dialer receives states even if it was mounted after a previous
  // call.
  try {
    const url = websocketEndpoint(baseUrl);
    void getCallSocket(url).catch(() => {
      if (
        callStateListeners.size > 0 ||
        incomingCallListeners.size > 0 ||
        operatorPromptListeners.size > 0
      ) {
        scheduleReconnect(url);
      }
    });
  } catch {
    // Keep the subscription; a later makeCall can still open the socket.
  }

  return () => {
    callStateListeners.delete(listener);
  };
}

/** Listens for incoming calls offered by the BFF and their removal. */
export function subscribeIncomingCalls(
  baseUrl: string | undefined,
  listener: (event: IncomingCallEvent) => void,
): () => void {
  incomingCallListeners.add(listener);

  try {
    const url = websocketEndpoint(baseUrl);
    void getCallSocket(url).catch(() => {
      if (callStateListeners.size > 0 || incomingCallListeners.size > 0) {
        scheduleReconnect(url);
      }
    });
  } catch {
    // Keep the subscription; a later makeCall can still open the socket.
  }

  return () => {
    incomingCallListeners.delete(listener);
  };
}

/**
 * Listens for prompts pushed by the BFF. Prompts are also re-sent when the
 * socket reconnects, so a refreshed workstation does not miss an open request.
 */
export function subscribeOperatorPrompts(
  baseUrl: string | undefined,
  listener: (event: OperatorPromptEvent) => void,
): () => void {
  operatorPromptListeners.add(listener);

  try {
    const url = websocketEndpoint(baseUrl);
    void getCallSocket(url).catch(() => {
      if (
        callStateListeners.size > 0 ||
        incomingCallListeners.size > 0 ||
        operatorPromptListeners.size > 0
      ) {
        scheduleReconnect(url);
      }
    });
  } catch {
    // Keep the subscription; a later makeCall can still open the socket.
  }

  return () => {
    operatorPromptListeners.delete(listener);
  };
}

/**
 * Answers an external operator prompt. The BFF resolves the waiting HTTP
 * request with this value and tells every other workstation to close it.
 */
export async function answerOperatorPrompt(
  baseUrl: string | undefined,
  requestId: string,
  value: string,
  signal?: AbortSignal,
): Promise<string> {
  const socket = await getCallSocket(websocketEndpoint(baseUrl), signal);

  if (signal?.aborted) throw abortError();

  return new Promise<string>((resolve, reject) => {
    let timer: ReturnType<typeof setTimeout> | undefined;

    const cleanup = () => {
      if (timer) clearTimeout(timer);
      signal?.removeEventListener('abort', onAbort);
    };

    const pending: PendingPromptAnswer = {
      resolve: (answer) => {
        cleanup();
        pendingPromptAnswers.delete(requestId);
        resolve(answer);
      },
      reject: (error) => {
        cleanup();
        pendingPromptAnswers.delete(requestId);
        reject(error);
      },
    };

    const onAbort = () => pending.reject(abortError());

    if (signal?.aborted) {
      pending.reject(abortError());
      return;
    }

    signal?.addEventListener('abort', onAbort, { once: true });

    timer = setTimeout(() => {
      pending.reject(
        new ApiError('Il servizio chiamate non ha risposto in tempo. Riprova.'),
      );
    }, CALL_TIMEOUT_MS);

    pendingPromptAnswers.set(requestId, pending);

    try {
      socket.send(
        JSON.stringify({
          type: 'operator-prompt-answer',
          requestId,
          value,
        }),
      );
    } catch {
      pending.reject(new ApiError('Invio della risposta non riuscito.'));
    }
  });
}

/**
 * Starts a call through the BFF WebSocket.
 *
 * The browser cannot open the 3CX `/callcontrol/ws` socket directly: browsers
 * do not allow custom Authorization headers and the client secret must stay on
 * the server. This function therefore sends the command to the BFF, which
 * forwards it to 3CX over its authenticated WebSocket using the same payload
 * as the working `3cx.js` script.
 */
export async function makeCall(
  baseUrl: string | undefined,
  destination: string,
  signal?: AbortSignal,
): Promise<MakeCallResult> {
  const socket = await getCallSocket(websocketEndpoint(baseUrl), signal);

  if (signal?.aborted) throw abortError();

  const requestId = createRequestId();

  return new Promise<MakeCallResult>((resolve, reject) => {
    let timer: ReturnType<typeof setTimeout> | undefined;

    const cleanup = () => {
      if (timer) clearTimeout(timer);
      signal?.removeEventListener('abort', onAbort);
    };

    const pending: PendingCall = {
      resolve: (result) => {
        cleanup();
        pendingCalls.delete(requestId);
        resolve(result);
      },
      reject: (error) => {
        cleanup();
        pendingCalls.delete(requestId);
        reject(error);
      },
    };

    const onAbort = () => pending.reject(abortError());

    if (signal?.aborted) {
      pending.reject(abortError());
      return;
    }

    signal?.addEventListener('abort', onAbort, { once: true });

    timer = setTimeout(() => {
      pending.reject(
        new ApiError('Il servizio chiamate non ha risposto in tempo. Riprova.'),
      );
    }, CALL_TIMEOUT_MS);

    pendingCalls.set(requestId, pending);

    try {
      socket.send(JSON.stringify({ type: 'makecall', requestId, destination }));
    } catch {
      pending.reject(new ApiError('Invio del comando di chiamata non riuscito.'));
    }
  });
}

/**
 * Routes a ringing incoming call to the chosen internal. The BFF sends the
 * 3CX `divert` command on the incoming-call listener socket.
 */
export async function divertCall(
  baseUrl: string | undefined,
  participantId: number,
  destination: string,
  signal?: AbortSignal,
): Promise<{ participantId: number; destination: string }> {
  const socket = await getCallSocket(websocketEndpoint(baseUrl), signal);

  if (signal?.aborted) throw abortError();

  const requestId = createRequestId();

  return new Promise((resolve, reject) => {
    let timer: ReturnType<typeof setTimeout> | undefined;

    const cleanup = () => {
      if (timer) clearTimeout(timer);
      signal?.removeEventListener('abort', onAbort);
    };

    const pending: PendingDivert = {
      resolve: (result) => {
        cleanup();
        pendingDiverts.delete(requestId);
        resolve(result);
      },
      reject: (error) => {
        cleanup();
        pendingDiverts.delete(requestId);
        reject(error);
      },
    };

    const onAbort = () => pending.reject(abortError());

    if (signal?.aborted) {
      pending.reject(abortError());
      return;
    }

    signal?.addEventListener('abort', onAbort, { once: true });

    timer = setTimeout(() => {
      pending.reject(
        new ApiError('Il servizio chiamate non ha risposto in tempo. Riprova.'),
      );
    }, CALL_TIMEOUT_MS);

    pendingDiverts.set(requestId, pending);

    try {
      socket.send(
        JSON.stringify({
          type: 'divert-call',
          requestId,
          participantId,
          destination,
        }),
      );
    } catch {
      pending.reject(new ApiError('Invio del comando di inoltro non riuscito.'));
    }
  });
}

/** Hangs up the active call (incoming or outgoing) through the BFF. */
export async function hangupCall(
  baseUrl: string | undefined,
  signal?: AbortSignal,
): Promise<void> {
  const socket = await getCallSocket(websocketEndpoint(baseUrl), signal);

  if (signal?.aborted) throw abortError();

  const requestId = createRequestId();

  return new Promise<void>((resolve, reject) => {
    let timer: ReturnType<typeof setTimeout> | undefined;

    const cleanup = () => {
      if (timer) clearTimeout(timer);
      signal?.removeEventListener('abort', onAbort);
    };

    const pending: PendingHangup = {
      resolve: () => {
        cleanup();
        pendingHangups.delete(requestId);
        resolve();
      },
      reject: (error) => {
        cleanup();
        pendingHangups.delete(requestId);
        reject(error);
      },
    };

    const onAbort = () => pending.reject(abortError());

    if (signal?.aborted) {
      pending.reject(abortError());
      return;
    }

    signal?.addEventListener('abort', onAbort, { once: true });

    timer = setTimeout(() => {
      pending.reject(
        new ApiError('Il servizio chiamate non ha risposto in tempo. Riprova.'),
      );
    }, CALL_TIMEOUT_MS);

    pendingHangups.set(requestId, pending);

    try {
      socket.send(JSON.stringify({ type: 'hangup', requestId }));
    } catch {
      pending.reject(new ApiError('Invio del comando di chiusura non riuscito.'));
    }
  });
}

function getCallSocket(url: string, signal?: AbortSignal): Promise<WebSocket> {
  if (callSocket?.readyState === WebSocket.OPEN && callSocketUrl === url) {
    return Promise.resolve(callSocket);
  }

  if (callSocketReady && callSocketUrl === url) {
    return withAbort(callSocketReady, signal);
  }

  closeCallSocket();
  callSocketUrl = url;

  const ready = openCallSocket(url)
    .then((socket) => {
      callSocket = socket;
      return socket;
    })
    .finally(() => {
      callSocketReady = null;
    });

  callSocketReady = ready;
  return withAbort(ready, signal);
}

function openCallSocket(url: string): Promise<WebSocket> {
  return new Promise<WebSocket>((resolve, reject) => {
    let socket: WebSocket;
    try {
      socket = new WebSocket(url);
    } catch {
      reject(new ApiError('Servizio chiamate non raggiungibile.'));
      return;
    }

    const timer = setTimeout(() => {
      cleanup();
      socket.close();
      reject(new ApiError('Connessione al servizio chiamate scaduta.'));
    }, CONNECT_TIMEOUT_MS);

    const cleanup = () => {
      clearTimeout(timer);
      socket.removeEventListener('open', onOpen);
      socket.removeEventListener('error', onError);
      socket.removeEventListener('close', onClose);
    };

    const onOpen = () => {
      cleanup();
      reconnectAttempts = 0;
      wireCallSocket(socket);
      resolve(socket);
    };

    const onError = () => {
      cleanup();
      try {
        socket.close();
      } catch {
        // The socket is already gone.
      }
      reject(
        new ApiError(
          'Servizio chiamate non raggiungibile. Controlla che il backend sia attivo.',
        ),
      );
    };

    const onClose = () => {
      cleanup();
      reject(new ApiError('Connessione al servizio chiamate chiusa.'));
    };

    socket.addEventListener('open', onOpen);
    socket.addEventListener('error', onError);
    socket.addEventListener('close', onClose);
  });
}

function wireCallSocket(socket: WebSocket): void {
  socket.addEventListener('message', (event) => {
    let message: CallResultMessage;
    try {
      message = JSON.parse(String(event.data)) as CallResultMessage;
    } catch {
      return;
    }

    if (message.type === 'call-state' && message.state) {
      for (const listener of callStateListeners) listener(message.state);
      return;
    }

    if (message.type === 'incoming-call' && message.call) {
      for (const listener of incomingCallListeners) {
        listener({ type: 'incoming', call: message.call });
      }
      return;
    }

    if (message.type === 'incoming-call-ended' && typeof message.participantId === 'number') {
      for (const listener of incomingCallListeners) {
        listener({ type: 'ended', participantId: message.participantId });
      }
      return;
    }

    if (message.type === 'operator-prompt' && message.prompt) {
      for (const listener of operatorPromptListeners) {
        listener({ type: 'prompt', prompt: message.prompt });
      }
      return;
    }

    if (
      message.type === 'operator-prompt-closed' &&
      typeof message.requestId === 'string'
    ) {
      // The answer ack also resolves the pending promise; removing it here keeps
      // the UI in sync when another workstation answered first.
      const pending = pendingPromptAnswers.get(message.requestId);
      if (pending && message.reason === 'answered') {
        pending.resolve(message.answer ?? '');
      }

      for (const listener of operatorPromptListeners) {
        listener({
          type: 'closed',
          requestId: message.requestId,
          reason: message.reason ?? 'closed',
        });
      }
      return;
    }

    if (message.type === 'operator-prompt-result' && message.requestId) {
      const pending = pendingPromptAnswers.get(message.requestId);
      if (!pending) return;

      if (message.ok === false) {
        pending.reject(new ApiError(message.error ?? 'Risposta non riuscita.'));
        return;
      }

      pending.resolve(message.answer ?? '');
      return;
    }

    if (message.type === 'divert-result' && message.requestId) {
      const pending = pendingDiverts.get(message.requestId);
      if (!pending) return;

      if (message.ok === false) {
        pending.reject(new ApiError(message.error ?? 'Inoltro non riuscito.'));
        return;
      }

      pending.resolve({
        participantId: message.participantId ?? 0,
        destination: message.destination ?? '',
      });
      return;
    }

    if (message.type === 'hangup-result' && message.requestId) {
      const pending = pendingHangups.get(message.requestId);
      if (!pending) return;

      if (message.ok === false) {
        pending.reject(new ApiError(message.error ?? 'Chiusura non riuscita.'));
        return;
      }

      pending.resolve();
      return;
    }

    if (message.type !== 'call-result' || !message.requestId) return;

    const pending = pendingCalls.get(message.requestId);
    if (!pending) return;

    if (message.ok === false) {
      pending.reject(new ApiError(message.error ?? 'Chiamata non riuscita.'));
      return;
    }

    pending.resolve({
      ok: true,
      destination: message.destination ?? '',
      extension: message.extension ?? '',
      result: message.result,
    });
  });

  socket.addEventListener('close', () => {
    if (callSocket !== socket) return;
    const url = callSocketUrl;
    callSocket = null;
    callSocketUrl = null;
    rejectPending(new ApiError('Connessione al servizio chiamate interrotta.'));
    rejectPendingDiverts(new ApiError('Connessione al servizio chiamate interrotta.'));
    rejectPendingHangups(new ApiError('Connessione al servizio chiamate interrotta.'));
    rejectPendingPromptAnswers(
      new ApiError('Connessione al servizio chiamate interrotta.'),
    );

    // The BFF socket also carries incoming-call notifications. Keep it alive
    // across backend restarts/network blips while somebody is listening.
    if (
      url &&
      (callStateListeners.size > 0 ||
        incomingCallListeners.size > 0 ||
        operatorPromptListeners.size > 0)
    ) {
      scheduleReconnect(url);
    }
  });
}

function scheduleReconnect(url: string): void {
  if (reconnectTimer) return;

  const delay = Math.min(1_000 * 2 ** Math.min(reconnectAttempts, 4), 15_000);
  reconnectAttempts += 1;

  reconnectTimer = setTimeout(() => {
    reconnectTimer = null;
    getCallSocket(url)
      .then(() => {
        reconnectAttempts = 0;
      })
      .catch(() => {
        scheduleReconnect(url);
      });
  }, delay);
}

function closeCallSocket(): void {
  const socket = callSocket;
  callSocket = null;
  callSocketUrl = null;
  callSocketReady = null;
  reconnectAttempts = 0;

  if (reconnectTimer) {
    clearTimeout(reconnectTimer);
    reconnectTimer = null;
  }

  if (!socket) return;
  socket.onclose = null;
  try {
    socket.close();
  } catch {
    // The socket is already closed.
  }
}

function rejectPending(error: Error): void {
  for (const pending of [...pendingCalls.values()]) pending.reject(error);
  pendingCalls.clear();
}

function rejectPendingDiverts(error: Error): void {
  for (const pending of [...pendingDiverts.values()]) pending.reject(error);
  pendingDiverts.clear();
}

function rejectPendingHangups(error: Error): void {
  for (const pending of [...pendingHangups.values()]) pending.reject(error);
  pendingHangups.clear();
}

function rejectPendingPromptAnswers(error: Error): void {
  for (const pending of [...pendingPromptAnswers.values()]) pending.reject(error);
  pendingPromptAnswers.clear();
}

function withAbort<T>(promise: Promise<T>, signal?: AbortSignal): Promise<T> {
  if (!signal) return promise;
  if (signal.aborted) return Promise.reject(abortError());

  return new Promise<T>((resolve, reject) => {
    const onAbort = () => {
      signal.removeEventListener('abort', onAbort);
      reject(abortError());
    };

    signal.addEventListener('abort', onAbort, { once: true });
    promise.then(
      (value) => {
        signal.removeEventListener('abort', onAbort);
        resolve(value);
      },
      (error: unknown) => {
        signal.removeEventListener('abort', onAbort);
        reject(error);
      },
    );
  });
}

function createRequestId(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `call-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
}

function abortError(): Error {
  if (typeof DOMException !== 'undefined') {
    return new DOMException('Aborted', 'AbortError');
  }
  return new Error('Aborted');
}
