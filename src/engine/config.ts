type RuntimeConfig = {
  authMode?: string;
  devUser?: string;
};

const runtime = (window as unknown as { __CC_CONFIG__?: RuntimeConfig }).__CC_CONFIG__;

export const engineConfig = {
  authMode: (runtime?.authMode ?? 'dev').toLowerCase(),
  devUser: runtime?.devUser ?? 'dev-operator',
};

export const isDevAuth = engineConfig.authMode === 'dev';
