import { apiBaseUrl } from './apiBase';
import type { CallHistoryResponse } from './types';

export async function fetchCallHistory(
  phone: string,
  signal?: AbortSignal,
  force = false,
): Promise<CallHistoryResponse> {
  const base = apiBaseUrl() ?? '';
  const query = new URLSearchParams({ phone });
  if (force) query.set('refresh', '1');

  const response = await fetch(`${base}/api/calls/history?${query}`, {
    method: 'GET',
    headers: { Accept: 'application/json' },
    signal,
  });

  const payload: unknown = await response.json().catch(() => null);
  if (!response.ok) {
    const message =
      payload && typeof payload === 'object' && 'error' in payload
        ? String((payload as { error?: unknown }).error)
        : `Il servizio storico ha risposto ${response.status}.`;
    throw new Error(message);
  }

  return payload as CallHistoryResponse;
}
