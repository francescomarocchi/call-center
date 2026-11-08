import type { CallControlConnection } from './connection.js';

/** Command pattern: encapsulates a Call Control RPC and its result mapping. */
export class CallControlCommand<T = unknown> {
  constructor(
    private readonly path: string,
    private readonly data?: Record<string, unknown>,
    private readonly map: (value: unknown) => T = (value) => value as T,
  ) {}

  execute(connection: CallControlConnection): Promise<T> {
    return connection
      .request(this.path, this.data)
      .then((value) => this.map(value));
  }
}

/** Command pattern for fire-and-forget requests such as `makecall`. */
export class CallControlSendCommand {
  constructor(
    private readonly path: string,
    private readonly data?: Record<string, unknown>,
  ) {}

  execute(connection: CallControlConnection): Promise<null> {
    return connection.sendAsync(this.path, this.data);
  }
}
