import { mkdir, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';

/**
 * Local journal of real calls observed through the 3CX Call Control API.
 *
 * The PBX's historical CDR (`CallHistoryView`) needs the Configuration API
 * (XAPI) permission. When that is not available, this journal still records the
 * calls placed from the operator workspace: 3CX drives the call, the BFF follows
 * the Call Control state, and the result is attached to the customer number.
 *
 * Entries are kept in memory and persisted as JSON so they survive a restart.
 */
export interface JournalCall {
  id: string;
  startedAt: string;
  endedAt: string | null;
  direction: 'outbound';
  phone: string;
  extension: string;
  answeredAt: string | null;
  answered: boolean;
  durationSeconds: number;
  outcome: string;
}

export interface StartJournalCall {
  phone: string;
  extension: string;
  at?: string;
}

export type JournalPhase = 'ringing' | 'dialing' | 'active';

const MAX_ENTRIES = 500;

export class CallJournal {
  private entries: JournalCall[] = [];
  private readonly loaded: Promise<void>;
  private persistChain: Promise<void> = Promise.resolve();

  constructor(private readonly file: string) {
    this.loaded = this.load();
  }

  get filePath(): string {
    return this.file;
  }

  async start(input: StartJournalCall): Promise<string> {
    await this.loaded;

    const entry: JournalCall = {
      id: `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`,
      startedAt: input.at ?? new Date().toISOString(),
      endedAt: null,
      direction: 'outbound',
      phone: input.phone,
      extension: input.extension,
      answeredAt: null,
      answered: false,
      durationSeconds: 0,
      outcome: 'In corso',
    };

    this.entries.push(entry);
    if (this.entries.length > MAX_ENTRIES) {
      this.entries = this.entries.slice(-MAX_ENTRIES);
    }
    this.persist();
    return entry.id;
  }

  /**
   * Synchronous on purpose: `start` has already awaited the initial load and
   * the journal must be up to date before the BFF broadcasts `ended`.
   */
  phase(
    id: string | undefined,
    phase: JournalPhase,
    at = new Date().toISOString(),
  ): void {
    if (!id) return;
    const entry = this.entries.find((item) => item.id === id);
    if (!entry || entry.endedAt) return;

    if (phase === 'active') {
      entry.answered = true;
      entry.answeredAt ??= at;
      entry.outcome = 'Risposta';
    }
    this.persist();
  }

  end(id: string | undefined, at = new Date().toISOString()): void {
    if (!id) return;
    const entry = this.entries.find((item) => item.id === id);
    if (!entry || entry.endedAt) return;

    entry.endedAt = at;
    entry.durationSeconds = entry.answeredAt
      ? Math.max(
          0,
          Math.round((Date.parse(at) - Date.parse(entry.answeredAt)) / 1_000),
        )
      : 0;
    entry.outcome = entry.answered ? 'Risposta' : 'Non risposta';
    this.persist();
  }

  async byPhone(phone: string, limit = 25): Promise<JournalCall[]> {
    await this.loaded;

    const digits = normalizeDigits(phone);
    return this.sorted()
      .filter((entry) => normalizeDigits(entry.phone) === digits)
      .slice(0, limit);
  }

  async all(limit = 100): Promise<JournalCall[]> {
    await this.loaded;
    return this.sorted().slice(0, limit);
  }

  /** Waits for pending writes (used by tests and graceful shutdown). */
  async flush(): Promise<void> {
    await this.loaded;
    await this.persistChain;
  }

  private sorted(): JournalCall[] {
    return [...this.entries].sort((left, right) =>
      right.startedAt.localeCompare(left.startedAt),
    );
  }

  private async load(): Promise<void> {
    try {
      const raw = await readFile(this.file, 'utf8');
      const parsed: unknown = JSON.parse(raw);
      if (!Array.isArray(parsed)) return;
      this.entries = parsed
        .filter(isJournalCall)
        .sort((left, right) => left.startedAt.localeCompare(right.startedAt))
        .slice(-MAX_ENTRIES);
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code !== 'ENOENT') {
        console.warn(
          '[journal] lettura non riuscita:',
          error instanceof Error ? error.message : error,
        );
      }
    }
  }

  private persist(): void {
    this.persistChain = this.persistChain
      .then(async () => {
        await mkdir(path.dirname(this.file), { recursive: true });
        await writeFile(this.file, JSON.stringify(this.entries, null, 2), 'utf8');
      })
      .catch((error: unknown) => {
        console.error(
          '[journal] salvataggio non riuscito:',
          error instanceof Error ? error.message : error,
        );
      });
  }
}

export function normalizeDigits(value: string): string {
  return value.replace(/\D/g, '').slice(-10);
}

function isJournalCall(value: unknown): value is JournalCall {
  if (!value || typeof value !== 'object') return false;
  const entry = value as Record<string, unknown>;
  return (
    typeof entry.id === 'string' &&
    typeof entry.phone === 'string' &&
    typeof entry.startedAt === 'string'
  );
}
