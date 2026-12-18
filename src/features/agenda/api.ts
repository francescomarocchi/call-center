import { getData, http } from '../../shared/api';
import type { CaseItem } from '../../shared/types';

export async function listCallbacks(): Promise<CaseItem[]> {
  return getData<CaseItem[]>('/cases/callbacks');
}

export async function listAgenda(): Promise<CaseItem[]> {
  return getData<CaseItem[]>('/cases/agenda');
}

export type UpdateCallbackPayload = {
  kind: 'Agreed' | 'Mine';
  callbackAtUtc: string;
  note?: string | null;
};

export async function updateCallback(
  caseId: number,
  callbackId: number,
  payload: UpdateCallbackPayload,
): Promise<CaseItem> {
  const { data } = await http.put<CaseItem>(
    `/cases/${caseId}/callbacks/${callbackId}`,
    payload,
  );
  return data;
}

export async function deleteCallback(caseId: number, callbackId: number): Promise<void> {
  await http.delete(`/cases/${caseId}/callbacks/${callbackId}`);
}
