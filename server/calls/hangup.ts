import { CallControlCommand } from '../callcontrol/command.js';
import type { CallControlConnection } from '../callcontrol/connection.js';
import { ThreeCxError, errorText } from '../callcontrol/errors.js';

export interface HangupTarget {
  sourceDn: string;
  /** Candidate legs in priority order. */
  participantIds: number[];
  onDropped: (participantId: number) => void;
}

/** `'ended'` means the call disappeared while resolving; nothing to drop. */
export type HangupResolution = HangupTarget | 'ended' | null;

/** Strategy: each implementation knows how to find a different call kind. */
export interface HangupStrategy {
  resolve(): Promise<HangupResolution> | HangupResolution;
}

export interface HangupServiceOptions {
  getConnection: () => Promise<CallControlConnection>;
  strategies: HangupStrategy[];
}

/**
 * Strategy + Command coordinator for `drop`.
 *
 * Strategies are tried in order (incoming, routed, outgoing). The first target
 * wins; the service then tries its candidate legs until 3CX accepts one.
 */
export class HangupService {
  constructor(private readonly options: HangupServiceOptions) {}

  async hangup(): Promise<unknown> {
    for (const strategy of this.options.strategies) {
      const resolution = await strategy.resolve();
      if (resolution === 'ended') return null;
      if (!resolution) continue;
      return this.drop(resolution);
    }

    throw new ThreeCxError('Nessuna chiamata attiva da terminare.');
  }

  private async drop(target: HangupTarget): Promise<unknown> {
    const connection = await this.options.getConnection();
    let lastError: unknown = null;

    for (const participantId of target.participantIds) {
      try {
        const result = await new CallControlCommand(
          `/callcontrol/${target.sourceDn}/participants/${participantId}/drop`,
          {},
        ).execute(connection);
        target.onDropped(participantId);
        return result;
      } catch (error) {
        console.warn(
          `[3cx] hangup drop ${participantId} fallito:`,
          errorText(error),
        );
        lastError = error;
      }
    }

    throw lastError ?? new ThreeCxError('Nessuna gamba da terminare.');
  }
}
