/** Errors shared by the 3CX adapter modules. */
export class ThreeCxError extends Error {
  readonly statusCode?: number;
  readonly response?: unknown;

  constructor(message: string, statusCode?: number, response?: unknown) {
    super(message);
    this.name = 'ThreeCxError';
    this.statusCode = statusCode;
    this.response = response;
  }
}

export function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}
