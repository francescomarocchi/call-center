type RuntimeConfig = {
  authMode?: string;
  devUser?: string;
  apiBaseUrl?: string;
  authApiBaseUrl?: string;
  realtimeTransport?: string;
  realtimeUrl?: string | null;
};

const runtime = (window as unknown as { __CC_CONFIG__?: RuntimeConfig }).__CC_CONFIG__;

function trimTrailingSlash(value: string): string {
  return value.endsWith('/') ? value.slice(0, -1) : value;
}

export const engineConfig = {
  authMode: (runtime?.authMode ?? 'dev').toLowerCase(),
  devUser: runtime?.devUser ?? 'dev-operator',
  apiBaseUrl: trimTrailingSlash(runtime?.apiBaseUrl ?? '/api'),
  authApiBaseUrl: trimTrailingSlash(runtime?.authApiBaseUrl ?? '/auth-api'),
  realtimeTransport: (runtime?.realtimeTransport ?? 'websocket').toLowerCase(),
  realtimeUrl: runtime?.realtimeUrl ?? null,
};

export const isDevAuth = engineConfig.authMode === 'dev';
