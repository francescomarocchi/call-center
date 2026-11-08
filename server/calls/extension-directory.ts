import { CallControlCommand } from '../callcontrol/command.js';
import type { CallControlConnection } from '../callcontrol/connection.js';
import { errorText } from '../callcontrol/errors.js';
import type { AppConfig } from '../config.js';
import { extractExtensionDns } from './extensions.js';

export interface ExtensionDirectoryOptions {
  config: AppConfig;
  getConnection: () => Promise<CallControlConnection>;
  onExtensions: (targets: string[]) => void;
}

const REFRESH_MS = 5 * 60_000;

/**
 * Repository + Observer for the PBX extension list.
 *
 * It owns the cached list, the fallback and the refresh policy, so the Facade
 * does not need to carry directory state and timers.
 */
export class ExtensionDirectory {
  private targets: string[] = [];
  private fetchedAt = 0;
  private lastError: string | null = null;
  private timer: NodeJS.Timeout | null = null;

  constructor(private readonly options: ExtensionDirectoryOptions) {}

  get(): string[] {
    return this.targets.length > 0
      ? [...this.targets]
      : [...this.options.config.routeTargets];
  }

  async refresh(force = false): Promise<string[]> {
    if (
      !force &&
      this.targets.length > 0 &&
      Date.now() - this.fetchedAt < REFRESH_MS
    ) {
      return this.get();
    }

    try {
      const connection = await this.options.getConnection();
      const response = await new CallControlCommand('/callcontrol').execute(
        connection,
      );
      const targets = extractExtensionDns(
        response,
        this.options.config.appDn,
      );

      this.targets = targets;
      this.fetchedAt = Date.now();
      this.lastError = null;
      this.options.onExtensions([...targets]);
      return this.get();
    } catch (error) {
      const message = errorText(error);
      if (message !== this.lastError) {
        console.warn(
          '[3cx] elenco interni da /callcontrol non disponibile:',
          message,
        );
        this.lastError = message;
      }
      return this.get();
    }
  }

  start(): void {
    if (this.timer) return;

    this.timer = setInterval(() => {
      void this.refresh(true);
    }, REFRESH_MS);
    this.timer.unref();
  }

  stop(): void {
    if (!this.timer) return;
    clearInterval(this.timer);
    this.timer = null;
  }
}
