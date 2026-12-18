import { getData, http } from '../../shared/api';
import { API_LONG_TIMEOUT_MS } from '../../shared/lib/constants';
import type {
  Carbodyshop,
  CaseCarbodyshopsResponse,
  CaseItem,
} from '../../shared/types';

export async function getCaseCarbodyshops(caseId: number): Promise<CaseCarbodyshopsResponse> {
  return getData<CaseCarbodyshopsResponse>(`/cases/${caseId}/carbodyshops`, {
    timeout: API_LONG_TIMEOUT_MS,
  });
}

export type StageCarbodyshopPayload = {
  carbodyshopId: number;
  slotKey: string;
};

export async function stageCarbodyshopSelection(
  caseId: number,
  payload: StageCarbodyshopPayload,
): Promise<CaseItem> {
  const { data } = await http.put<CaseItem>(
    `/cases/${caseId}/carbodyshop-selection`,
    payload,
    { timeout: API_LONG_TIMEOUT_MS },
  );
  return data;
}

export async function clearCarbodyshopSelection(caseId: number): Promise<CaseItem> {
  const { data } = await http.delete<CaseItem>(`/cases/${caseId}/carbodyshop-selection`);
  return data;
}

export type CarbodyshopPayload = {
  name: string;
  contactName?: string | null;
  contactPhone?: string | null;
  contactEmail?: string | null;
  street: string;
  houseNumber?: string | null;
  city: string;
  province?: string | null;
  postalCode?: string | null;
  country?: string | null;
  isActive: boolean;
  notes?: string | null;
  insuranceIds: number[];
  slots: unknown;
};

export async function listCarbodyshops(): Promise<Carbodyshop[]> {
  return getData<Carbodyshop[]>('/carbodyshops');
}

export async function createCarbodyshop(payload: CarbodyshopPayload): Promise<Carbodyshop> {
  const { data } = await http.post<Carbodyshop>('/carbodyshops', payload, {
    timeout: API_LONG_TIMEOUT_MS,
  });
  return data;
}

export async function updateCarbodyshop(
  id: number,
  payload: CarbodyshopPayload,
): Promise<Carbodyshop> {
  const { data } = await http.put<Carbodyshop>(`/carbodyshops/${id}`, payload, {
    timeout: API_LONG_TIMEOUT_MS,
  });
  return data;
}

export async function deleteCarbodyshop(id: number): Promise<void> {
  await http.delete(`/carbodyshops/${id}`);
}
