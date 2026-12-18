import { getData, http } from '../../shared/api';
import type { CaseFilters, CaseItem, CaseQueue } from '../../shared/types';

export type { CaseFilters, CaseQueue };

export async function listCases(filters: CaseFilters): Promise<CaseItem[]> {
  return getData<CaseItem[]>('/cases', {
    params: {
      queue: filters.queue === 'all' ? undefined : filters.queue,
      search: filters.search.trim() || undefined,
    },
  });
}

export async function nextCase(): Promise<CaseItem> {
  const { data } = await http.post<CaseItem>('/cases/next');
  return data;
}

export async function assignCase(caseId: number, operatorId: number | null): Promise<CaseItem> {
  const { data } = await http.post<CaseItem>(`/cases/${caseId}/assignment`, { operatorId });
  return data;
}
