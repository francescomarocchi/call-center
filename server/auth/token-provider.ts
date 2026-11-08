import axios from 'axios';
import { ThreeCxError, errorText } from '../callcontrol/errors.js';
import type { TokenPayload } from '../callcontrol/wire.js';
import type { AppConfig } from '../config.js';

/**
 * Owns the OAuth client-credentials token.
 *
 * 3CX invalidates older tokens when it issues a new one for the same client,
 * so callers that open a new WebSocket ask for a forced refresh.
 */
export class TokenProvider {
  private token: string | null = null;
  private expiresAt = 0;

  constructor(private readonly config: AppConfig) {}

  hasToken(): boolean {
    return this.token !== null;
  }

  isFresh(): boolean {
    return Boolean(this.token && Date.now() < this.expiresAt - 60_000);
  }

  clear(): void {
    this.token = null;
    this.expiresAt = 0;
  }

  async get(forceRefresh = false): Promise<string> {
    if (!forceRefresh && this.isFresh() && this.token) {
      return this.token;
    }

    const body = new URLSearchParams({
      grant_type: 'client_credentials',
      client_id: this.config.clientId,
      client_secret: this.config.clientSecret,
    });
    if (this.config.scope) body.set('scope', this.config.scope);

    let status: number;
    let payload: TokenPayload | unknown;
    try {
      // axios is what the working 3cx.js script uses.
      const response = await axios.post<TokenPayload>(
        `https://${this.config.pbxHost}/connect/token`,
        body,
        {
          headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
          timeout: this.config.tokenTimeoutMs,
          validateStatus: () => true,
        },
      );
      status = response.status;
      payload = response.data;
    } catch (error) {
      throw new ThreeCxError(`Richiesta token 3CX fallita: ${errorText(error)}`);
    }

    if (status < 200 || status >= 300) {
      const detail =
        typeof payload === 'string' && payload && !payload.startsWith('<')
          ? `: ${payload.slice(0, 300)}`
          : '';
      const message =
        status >= 500
          ? `Il PBX non è raggiungibile (${status} dal gateway).`
          : `3CX ha rifiutato le credenziali o lo scope (${status})${detail}.`;
      throw new ThreeCxError(message, status, payload);
    }

    const tokenPayload = payload as TokenPayload;
    if (!tokenPayload?.access_token) {
      throw new ThreeCxError('La risposta di 3CX non contiene un access_token.');
    }

    this.token = tokenPayload.access_token;
    this.expiresAt = Date.now() + (tokenPayload.expires_in ?? 3600) * 1000;
    return this.token;
  }
}
