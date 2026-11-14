import { randomUUID } from 'node:crypto';

export interface PromptOption {
  value: string;
  label: string;
}

export interface PromptInput {
  title?: string;
  question?: string;
  /** Strings or `{ value, label }` objects. `undefined` is resolved by the caller. */
  options?: unknown;
  /** When true the operator may type a value that is not in `options`. */
  allowCustom?: boolean;
  timeoutMs?: number;
  meta?: Record<string, unknown>;
}

/** Payload sent to every connected browser. */
export interface OperatorPrompt {
  requestId: string;
  title: string;
  question: string;
  options: PromptOption[];
  allowCustom: boolean;
  createdAt: string;
  expiresAt: string;
  meta?: Record<string, unknown>;
}

export type PromptResolution =
  | {
      status: 'answered';
      requestId: string;
      answer: string;
      at: string;
      latencyMs: number;
    }
  | {
      status: 'timeout';
      requestId: string;
      at: string;
      latencyMs: number;
    }
  | {
      status: 'cancelled';
      requestId: string;
      at: string;
      latencyMs: number;
      reason: string;
    };

export interface PromptRequest {
  prompt: OperatorPrompt;
  result: Promise<PromptResolution>;
}

export interface PromptManagerOptions {
  /** Transport callback. Keep the manager free of Express/WebSocket details. */
  broadcast: (payload: unknown) => void;
  defaultTimeoutMs?: number;
  maxTimeoutMs?: number;
  maxOptions?: number;
  now?: () => number;
  createId?: () => string;
}

export class PromptValidationError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'PromptValidationError';
  }
}

interface PendingPrompt {
  prompt: OperatorPrompt;
  startedAt: number;
  timeoutMs: number;
  timer: NodeJS.Timeout;
  resolve: (resolution: PromptResolution) => void;
}

const DEFAULT_TIMEOUT_MS = 30_000;
const MAX_TIMEOUT_MS = 120_000;
const MAX_OPTIONS = 50;

/**
 * Holds externally triggered questions until a browser answers them over the
 * existing `/ws` channel. The first valid answer wins; all other browser
 * windows are told to close their copy of the popup.
 *
 * The manager is transport-agnostic: `request()` returns a promise that the
 * HTTP adapter can await, while `broadcast()` sends the popup to the UI.
 */
export class PromptManager {
  private readonly pending = new Map<string, PendingPrompt>();
  private readonly defaultTimeoutMs: number;
  private readonly maxTimeoutMs: number;
  private readonly maxOptions: number;
  private readonly now: () => number;
  private readonly createId: () => string;

  constructor(private readonly options: PromptManagerOptions) {
    this.defaultTimeoutMs = positiveOr(
      options.defaultTimeoutMs,
      DEFAULT_TIMEOUT_MS,
    );
    this.maxTimeoutMs = positiveOr(options.maxTimeoutMs, MAX_TIMEOUT_MS);
    this.maxOptions = positiveOr(options.maxOptions, MAX_OPTIONS);
    this.now = options.now ?? Date.now;
    this.createId = options.createId ?? (() => `prompt-${randomUUID()}`);
  }

  /** Currently unanswered prompts, oldest first (snapshot for reconnecting UIs). */
  getPending(): OperatorPrompt[] {
    return [...this.pending.values()]
      .sort((left, right) => left.startedAt - right.startedAt)
      .map((entry) => entry.prompt);
  }

  hasPending(): boolean {
    return this.pending.size > 0;
  }

  request(input: PromptInput): PromptRequest {
    const startedAt = this.now();
    const timeoutMs = clampTimeout(
      input.timeoutMs,
      this.defaultTimeoutMs,
      this.maxTimeoutMs,
    );
    const title = input.title?.trim() || 'Richiesta operatore';
    const question = input.question?.trim() || title;
    const options = normalizeOptions(input.options, this.maxOptions);
    const allowCustom = input.allowCustom === true;

    if (options.length === 0 && !allowCustom) {
      throw new PromptValidationError(
        'Specifica almeno un’opzione oppure imposta allowCustom.',
      );
    }

    const requestId = this.createId();
    const prompt: OperatorPrompt = {
      requestId,
      title,
      question,
      options,
      allowCustom,
      createdAt: new Date(startedAt).toISOString(),
      expiresAt: new Date(startedAt + timeoutMs).toISOString(),
      ...(input.meta ? { meta: input.meta } : {}),
    };

    let resolve!: (resolution: PromptResolution) => void;
    const result = new Promise<PromptResolution>((done) => {
      resolve = done;
    });

    const timer = setTimeout(() => {
      this.settle(requestId, {
        status: 'timeout',
        requestId,
        at: new Date(this.now()).toISOString(),
        latencyMs: this.now() - startedAt,
      });
    }, timeoutMs);
    timer.unref?.();

    this.pending.set(requestId, {
      prompt,
      startedAt,
      timeoutMs,
      timer,
      resolve,
    });

    this.broadcast({ type: 'operator-prompt', prompt });
    return { prompt, result };
  }

  /**
   * Applies an answer coming from a browser. Returns `false` when the prompt
   * is unknown/expired or the value is not one of the allowed options.
   */
  answer(
    requestId: string,
    value: unknown,
  ): { ok: true; answer: string } | { ok: false; error: string } {
    const entry = this.pending.get(requestId);
    if (!entry) {
      return { ok: false, error: 'Richiesta non trovata o già chiusa.' };
    }

    const answer = typeof value === 'string' ? value.trim() : '';
    if (!answer) {
      return { ok: false, error: 'Risposta mancante.' };
    }

    const allowed = entry.prompt.options.some(
      (option) => option.value === answer,
    );
    if (!allowed && !entry.prompt.allowCustom) {
      return {
        ok: false,
        error: `Risposta non valida. Valori ammessi: ${entry.prompt.options
          .map((option) => option.value)
          .join(', ')}.`,
      };
    }

    this.settle(requestId, {
      status: 'answered',
      requestId,
      answer,
      at: new Date(this.now()).toISOString(),
      latencyMs: this.now() - entry.startedAt,
    });
    return { ok: true, answer };
  }

  /** Fails every waiting request, e.g. while shutting the server down. */
  cancelAll(reason = 'server-shutdown'): number {
    const ids = [...this.pending.keys()];
    for (const requestId of ids) {
      const entry = this.pending.get(requestId);
      if (!entry) continue;
      this.settle(requestId, {
        status: 'cancelled',
        requestId,
        at: new Date(this.now()).toISOString(),
        latencyMs: this.now() - entry.startedAt,
        reason,
      });
    }
    return ids.length;
  }

  /** Cancels a single request, e.g. when the external caller disconnects. */
  cancel(requestId: string, reason = 'cancelled'): boolean {
    const entry = this.pending.get(requestId);
    if (!entry) return false;

    this.settle(requestId, {
      status: 'cancelled',
      requestId,
      at: new Date(this.now()).toISOString(),
      latencyMs: this.now() - entry.startedAt,
      reason,
    });
    return true;
  }

  private settle(requestId: string, resolution: PromptResolution): void {
    const entry = this.pending.get(requestId);
    if (!entry) return;

    clearTimeout(entry.timer);
    this.pending.delete(requestId);

    this.broadcast({
      type: 'operator-prompt-closed',
      requestId,
      reason: resolution.status,
      ...(resolution.status === 'answered'
        ? { answer: resolution.answer }
        : {}),
      at: resolution.at,
    });

    entry.resolve(resolution);
  }

  private broadcast(payload: unknown): void {
    try {
      this.options.broadcast(payload);
    } catch {
      // A broken UI socket must not leave the external HTTP request hanging.
    }
  }
}

/** Normalizes strings/objects and removes duplicates without throwing. */
export function normalizeOptions(
  raw: unknown,
  maxOptions = MAX_OPTIONS,
): PromptOption[] {
  if (!Array.isArray(raw)) return [];

  const seen = new Set<string>();
  const options: PromptOption[] = [];

  for (const item of raw) {
    const parsed = parseOption(item);
    if (!parsed || seen.has(parsed.value)) continue;
    seen.add(parsed.value);
    options.push(parsed);
    if (options.length >= maxOptions) break;
  }

  return options;
}

function parseOption(item: unknown): PromptOption | null {
  if (typeof item === 'string') {
    const value = item.trim();
    return value ? { value, label: value } : null;
  }

  if (!item || typeof item !== 'object' || Array.isArray(item)) return null;

  const record = item as Record<string, unknown>;
  const value = typeof record.value === 'string' ? record.value.trim() : '';
  if (!value) return null;
  const label =
    typeof record.label === 'string' && record.label.trim()
      ? record.label.trim()
      : value;

  return { value, label };
}

function positiveOr(value: number | undefined, fallback: number): number {
  return typeof value === 'number' && Number.isFinite(value) && value > 0
    ? Math.trunc(value)
    : fallback;
}

function clampTimeout(
  value: number | undefined,
  fallback: number,
  max: number,
): number {
  const timeout = positiveOr(value, fallback);
  return Math.min(timeout, max);
}
