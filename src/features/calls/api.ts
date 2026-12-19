import { getData, http } from '../../shared/api';
import { API_LONG_TIMEOUT_MS } from '../../shared/lib/constants';
import type { CallRecord } from '../../shared/types';

export type CallFilters = {
  direction?: string;
  caseId?: number;
  take?: number;
};

export async function listCalls(filters: CallFilters = {}): Promise<CallRecord[]> {
  return getData<CallRecord[]>('/calls', {
    params: {
      direction: filters.direction || undefined,
      caseId: filters.caseId ?? undefined,
      take: filters.take ?? undefined,
    },
  });
}

export async function startOutbound(
  caseId: number,
): Promise<{ id: number; phone: string; extension: string }> {
  const { data } = await http.post<{ id: number; phone: string; extension: string }>(
    '/calls/outbound',
    { caseId },
    { timeout: API_LONG_TIMEOUT_MS },
  );
  return data;
}

export async function linkCallCase(recordId: number, caseId: number): Promise<CallRecord> {
  const { data } = await http.put<CallRecord>(`/calls/${recordId}/case`, { caseId });
  return data;
}

export type HangupResult = {
  ok: boolean;
  dropped: number;
  warning: string | null;
};

export async function hangupCall(
  kind: 'outbound' | 'inbound',
  id: string,
): Promise<HangupResult> {
  const { data } = await http.post<HangupResult>('/calls/hangup', { kind, id });
  return data;
}
