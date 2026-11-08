import 'dotenv/config';

function required(name: string): string {
  const value = process.env[name]?.trim();
  if (!value) throw new Error(`Variabile d'ambiente mancante: ${name}`);
  return value;
}

function positiveInt(name: string, fallback: number): number {
  const raw = process.env[name]?.trim();
  if (!raw) return fallback;
  const value = Number(raw);
  if (!Number.isFinite(value) || value <= 0) {
    throw new Error(`Valore non valido per ${name}: ${raw}`);
  }
  return Math.trunc(value);
}

function normalizeHost(value: string): string {
  return value
    .replace(/^https?:\/\//i, '')
    .replace(/\/+$/, '')
    .trim();
}

function normalizeDid(value: string): string {
  return value.replace(/\D/g, '');
}

function list(value: string | undefined, fallback: string): string[] {
  return (value ?? fallback)
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean);
}

const clientId = required('PBX_CLIENT_ID');

export const config = {
  port: positiveInt('PORT', 8787),
  pbxHost: normalizeHost(required('PBX_HOST')),
  clientId,
  clientSecret: required('PBX_CLIENT_SECRET'),
  /** Extension the BFF places outbound calls from. Must be controlled by the service principal. */
  extension: required('PBX_EXTENSION'),
  /** DN of the service principal that receives incoming calls (defaults to the client id). */
  appDn: process.env.PBX_APP_DN?.trim() || clientId,
  /** Only calls to this DID are offered to the dialer. Empty = all incoming calls. */
  incomingDid: normalizeDid(process.env.PBX_INCOMING_DID ?? '390244401621'),
  /**
   * Emergency fallback if `GET /callcontrol` is unavailable. Normally empty:
   * the dialer offers the PBX extensions discovered from Call Control.
   */
  routeTargets: list(process.env.PBX_ROUTE_TARGETS, ''),
  /** OAuth scope. Set to an empty string to omit it (as the official 3CX SDK does). */
  scope: process.env.PBX_SCOPE?.trim() ?? 'xapi',
  corsOrigins: (process.env.CORS_ORIGINS ?? 'http://localhost:5173')
    .split(',')
    .map((origin) => origin.trim())
    .filter(Boolean),
  requestTimeoutMs: positiveInt('PBX_REQUEST_TIMEOUT_MS', 15_000),
  tokenTimeoutMs: positiveInt('PBX_TOKEN_TIMEOUT_MS', 10_000),
} as const;

export type AppConfig = typeof config;
