import { getData, http } from '../../shared/api';
import type { CaseItem } from '../../shared/types';

export async function lookupCases(query: string): Promise<CaseItem[]> {
  return getData<CaseItem[]>('/cases/lookup', {
    params: { q: query.trim() },
  });
}

export type PromptAnswerResult = {
  requestId: string;
  ok: boolean;
  answer: string | null;
  error: string | null;
};

export async function answerPrompt(
  requestId: string,
  value: string,
  caseId: number | null = null,
): Promise<PromptAnswerResult> {
  const { data } = await http.post<PromptAnswerResult>(
    `/prompts/${encodeURIComponent(requestId)}/answer`,
    { value, caseId },
  );
  return data;
}

export async function dismissCallWaiting(id: string): Promise<{ id: string; closed: boolean }> {
  const { data } = await http.post<{ id: string; closed: boolean }>(
    `/me/call-waiting/${encodeURIComponent(id)}/dismiss`,
  );
  return data;
}
