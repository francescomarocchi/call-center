/**
 * Optional BFF origin for a separately hosted workspace. In development the
 * Vite proxy keeps everything same-origin, so this is normally undefined.
 */
export function apiBaseUrl(): string | undefined {
  const value = (import.meta.env.VITE_API_BASE_URL ?? '').trim();
  return value ? value.replace(/\/+$/, '') : undefined;
}
