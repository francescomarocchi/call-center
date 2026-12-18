import { getData, http } from '../../shared/api';
import { API_LONG_TIMEOUT_MS } from '../../shared/lib/constants';
import type { CaseItem, CaseNote } from '../../shared/types';

export async function openCase(caseId: number): Promise<CaseItem> {
  const { data } = await http.post<CaseItem>(`/cases/${caseId}/open`);
  return data;
}

export async function releaseCase(caseId: number): Promise<CaseItem> {
  const { data } = await http.post<CaseItem>(`/cases/${caseId}/release`);
  return data;
}

export type WrapUpSummary = 'DecisionTaken' | 'CallbackAgreed' | 'NotReached';
export type WrapUpOutcome = 'Channeled' | 'NotChanneled' | 'NotChannelable';
export type WrapUpReason = 'NoAnswer' | 'Busy' | 'WrongNumber';

export type WrapUpPayload = {
  summary: WrapUpSummary;
  summaryNote?: string | null;
  summaryReason?: WrapUpReason | null;
  outcome?: WrapUpOutcome | null;
  outcomeSubstate?: string | null;
  callbackAtUtc?: string | null;
  callbackNote?: string | null;
  appointmentAtUtc?: string | null;
  claimNumber?: string | null;
  callId?: number | null;
};

export async function wrapUpCase(caseId: number, payload: WrapUpPayload): Promise<CaseItem> {
  const { data } = await http.post<CaseItem>(`/cases/${caseId}/wrap-up`, payload);
  return data;
}

export async function setClaimNumber(caseId: number, claimNumber: string): Promise<CaseItem> {
  const { data } = await http.post<CaseItem>(`/cases/${caseId}/claim-number`, { claimNumber });
  return data;
}

export type UpdateCaseAddressPayload = {
  street: string;
  houseNumber?: string | null;
  city: string;
  province?: string | null;
  postalCode?: string | null;
  country?: string | null;
};

export async function updateCaseAddress(
  caseId: number,
  payload: UpdateCaseAddressPayload,
): Promise<CaseItem> {
  const { data } = await http.put<CaseItem>(`/cases/${caseId}/address`, payload, {
    timeout: API_LONG_TIMEOUT_MS,
  });
  return data;
}

export async function getCase(caseId: number): Promise<CaseItem> {
  return getData<CaseItem>(`/cases/${caseId}`);
}

export async function listCaseNotes(caseId: number): Promise<CaseNote[]> {
  return getData<CaseNote[]>(`/cases/${caseId}/notes`);
}

export async function createCaseNote(
  caseId: number,
  body: string,
  visibility: 'Internal' | 'External' = 'Internal',
): Promise<CaseNote> {
  const { data } = await http.post<CaseNote>(`/cases/${caseId}/notes`, { body, visibility });
  return data;
}
