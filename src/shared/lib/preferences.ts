const PREFERENCE_PREFIX = 'callcenter.';

export function readStringPreference<T extends string>(
  key: string,
  allowed: readonly T[],
  fallback: T,
): T {
  try {
    const raw = window.localStorage.getItem(`${PREFERENCE_PREFIX}${key}`);
    return raw !== null && (allowed as readonly string[]).includes(raw)
      ? (raw as T)
      : fallback;
  } catch {
    return fallback;
  }
}

export function readBooleanPreference(
  key: string,
  fallback = false,
  legacyKey?: string,
): boolean {
  try {
    const raw = window.localStorage.getItem(`${PREFERENCE_PREFIX}${key}`);
    if (raw === 'true' || raw === 'false') {
      return raw === 'true';
    }
    if (legacyKey) {
      const legacy = window.localStorage.getItem(legacyKey);
      if (legacy === 'true' || legacy === 'false') {
        window.localStorage.setItem(`${PREFERENCE_PREFIX}${key}`, legacy);
        window.localStorage.removeItem(legacyKey);
        return legacy === 'true';
      }
    }
    return fallback;
  } catch {
    return fallback;
  }
}

export function writePreference(key: string, value: string | boolean): void {
  try {
    window.localStorage.setItem(`${PREFERENCE_PREFIX}${key}`, String(value));
  } catch {
    // Storage can be unavailable in private/restricted contexts; the UI still works.
  }
}
