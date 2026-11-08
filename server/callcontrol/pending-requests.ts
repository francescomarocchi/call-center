interface PendingRequest {
  resolve: (value: unknown) => void;
  reject: (error: Error) => void;
  timer: NodeJS.Timeout;
}

/**
 * Correlates `RequestID`-based WebSocket requests with their responses.
 *
 * 3CX answers a request with an `event_type: 4` packet carrying the same
 * `RequestID`; keeping that bookkeeping in one place avoids a pending map and
 * timer logic in every command implementation.
 */
export class PendingRequests {
  private readonly pending = new Map<string, PendingRequest>();

  constructor(
    private readonly timeoutMs: number,
    private readonly timeoutError: () => Error,
  ) {}

  get size(): number {
    return this.pending.size;
  }

  has(requestId: string): boolean {
    return this.pending.has(requestId);
  }

  create(requestId: string): Promise<unknown> {
    return new Promise<unknown>((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(requestId);
        reject(this.timeoutError());
      }, this.timeoutMs);
      timer.unref();

      this.pending.set(requestId, { resolve, reject, timer });
    });
  }

  settle(requestId: string, value: unknown): boolean {
    const pending = this.pending.get(requestId);
    if (!pending) return false;

    clearTimeout(pending.timer);
    this.pending.delete(requestId);
    pending.resolve(value);
    return true;
  }

  fail(requestId: string, error: Error): boolean {
    const pending = this.pending.get(requestId);
    if (!pending) return false;

    clearTimeout(pending.timer);
    this.pending.delete(requestId);
    pending.reject(error);
    return true;
  }

  rejectAll(error: Error): void {
    for (const pending of this.pending.values()) {
      clearTimeout(pending.timer);
      pending.reject(error);
    }
    this.pending.clear();
  }
}
