import axios from 'axios';
import i18n from '../i18n';
import { engineConfig, isDevAuth } from './config';
import { API_LONG_TIMEOUT_MS, API_TIMEOUT_MS } from './constants';
import { getToken } from './session';
import type { CallRecord, CaseNote, CaseItem, CallWindow, Insurance, Me } from './types';

const http = axios.create({ baseURL: engineConfig.apiBaseUrl, timeout: API_TIMEOUT_MS });

http.interceptors.request.use((config) => {
  const token = getToken();
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  if (isDevAuth) {
    config.headers['X-Dev-User'] = engineConfig.devUser;
  }
  return config;
});

type LoginResponse = {
  token?: string;
  responseType?: string;
};

export async function login(username: string, password: string): Promise<string> {
  const { data } = await axios.post<LoginResponse>(
    `${engineConfig.authApiBaseUrl}/v2/login`,
    { username, password },
    { withCredentials: true },
  );

  if (!data.token) {
    throw new Error(
      data.responseType
        ? i18n.t('errors.loginIncomplete', { responseType: data.responseType })
        : i18n.t('errors.loginNoToken'),
    );
  }

  return data.token;
}

export async function getMe(): Promise<Me | null> {
  const response = await http.get<Me>('/me', {
    validateStatus: (status) => status === 200 || status === 404,
  });
  return response.status === 200 ? response.data : null;
}

/** Initial state snapshot; lets a future notification transport resync without socket replay. */
export async function getRealtimeSnapshot(): Promise<unknown[]> {
  const { data } = await http.get<{ messages: unknown[] }>('/me/realtime-snapshot');
  return data.messages;
}

export async function listInsurances(): Promise<Insurance[]> {
  const { data } = await http.get<Insurance[]>('/insurances');
  return data;
}

export async function activate(insuranceCode: string, extension: string): Promise<Me> {
  const { data } = await http.post<Me>('/me/activate', { insuranceCode, extension });
  return data;
}

export async function setExtension(extension: string): Promise<Me> {
  const { data } = await http.put<Me>('/me/extension', { extension });
  return data;
}

export type PauseResponse = {
  me: Me;
  queueStatusUpdated: boolean;
};

export async function setPause(paused: boolean): Promise<PauseResponse> {
  const { data } = await http.put<PauseResponse>('/me/pause', { paused });
  return data;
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

export async function setCompany(insuranceCode: string): Promise<Me> {
  const { data } = await http.put<Me>('/me/company', { insuranceCode });
  return data;
}

export type CaseQueue =
  | 'all'
  | 'claim-not-open'
  | 'claim-open'
  | 'callback'
  | 'waiting-claim'
  | 'closed'
  // Kept for bookmarked links and the earlier tabs.
  | 'todo'
  | 'progress'
  | 'mine';

export type CaseFilters = {
  queue: CaseQueue;
  search: string;
};

export async function listCases(filters: CaseFilters): Promise<CaseItem[]> {
  const { data } = await http.get<CaseItem[]>('/cases', {
    params: {
      queue: filters.queue === 'all' ? undefined : filters.queue,
      search: filters.search.trim() || undefined,
    },
  });
  return data;
}

export type QueueParticipant = {
  number: string;
  name: string;
  skillGroup: string;
};

export type PbxQueue = {
  id: string;
  number: string;
  name: string;
  agents: QueueParticipant[];
};

export type PbxExtension = {
  number: string;
  name: string;
};

export type QueueCatalog = {
  queues: PbxQueue[];
  extensions: PbxExtension[];
};

export type QueueAgentPayload = {
  number: string;
  skillGroup?: string | null;
};

export async function getQueueCatalog(): Promise<QueueCatalog> {
  const { data } = await http.get<QueueCatalog>('/telephony/queues', {
    timeout: API_LONG_TIMEOUT_MS,
  });
  return data;
}

export async function updateQueueAgents(
  queueNumber: string,
  agents: QueueAgentPayload[],
): Promise<PbxQueue> {
  const { data } = await http.put<PbxQueue>(
    `/telephony/queues/${encodeURIComponent(queueNumber)}/agents`,
    { agents },
    { timeout: API_LONG_TIMEOUT_MS },
  );
  return data;
}

export type SettingsInsurance = {
  id: number;
  code: string;
  name: string;
  contactPhone: string | null;
};

export type AppSettings = {
  callWindowEnabled: boolean;
  callWindowStartHour: number;
  callWindowEndHour: number;
  callWindowTimeZone: string;
  defaultMaxAttempts: number;
  wrapUpSeconds: number;
  callbackReminderMinutes: number;
  callbackWarningMinutes: number;
  callbackUrgentMinutes: number;
  callbackBannerRefreshSeconds: number;
  callbackReminderRefreshSeconds: number;
  agendaRefreshSeconds: number;
  callbackListHorizonHours: number;
  callbackListLimit: number;
  listPageSize: number;
  listMaxPageSize: number;
  caseSearchMinChars: number;
  caseSearchLimit: number;
  caseNotesLimit: number;
  insurances: SettingsInsurance[];
  updatedAtUtc: string;
  updatedByName: string | null;
};

export type UpdateSettingsPayload = {
  callWindowEnabled: boolean;
  callWindowStartHour: number;
  callWindowEndHour: number;
  callWindowTimeZone: string;
  defaultMaxAttempts: number;
  wrapUpSeconds: number;
  callbackReminderMinutes: number;
  callbackWarningMinutes: number;
  callbackUrgentMinutes: number;
  callbackBannerRefreshSeconds: number;
  callbackReminderRefreshSeconds: number;
  agendaRefreshSeconds: number;
  callbackListHorizonHours: number;
  callbackListLimit: number;
  listPageSize: number;
  listMaxPageSize: number;
  caseSearchMinChars: number;
  caseSearchLimit: number;
  caseNotesLimit: number;
  insurances: Array<{ id: number; contactPhone: string | null }>;
};

export async function getSettings(): Promise<AppSettings> {
  const { data } = await http.get<AppSettings>('/settings');
  return data;
}

export async function updateSettings(payload: UpdateSettingsPayload): Promise<AppSettings> {
  const { data } = await http.put<AppSettings>('/settings', payload);
  return data;
}

export async function lookupCases(query: string): Promise<CaseItem[]> {
  const { data } = await http.get<CaseItem[]>('/cases/lookup', {
    params: { q: query.trim() },
  });
  return data;
}

export async function listCallbacks(): Promise<CaseItem[]> {
  const { data } = await http.get<CaseItem[]>('/cases/callbacks');
  return data;
}

export async function listAgenda(): Promise<CaseItem[]> {
  const { data } = await http.get<CaseItem[]>('/cases/agenda');
  return data;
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

export async function nextCase(): Promise<CaseItem> {
  const { data } = await http.post<CaseItem>('/cases/next');
  return data;
}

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

export async function assignCase(caseId: number, operatorId: number | null): Promise<CaseItem> {
  const { data } = await http.post<CaseItem>(`/cases/${caseId}/assignment`, { operatorId });
  return data;
}

export async function getCase(caseId: number): Promise<CaseItem> {
  const { data } = await http.get<CaseItem>(`/cases/${caseId}`);
  return data;
}

export async function listCaseNotes(caseId: number): Promise<CaseNote[]> {
  const { data } = await http.get<CaseNote[]>(`/cases/${caseId}/notes`);
  return data;
}

export async function createCaseNote(
  caseId: number,
  body: string,
  visibility: 'Internal' | 'External' = 'Internal',
): Promise<CaseNote> {
  const { data } = await http.post<CaseNote>(`/cases/${caseId}/notes`, { body, visibility });
  return data;
}

export type CallFilters = {
  direction?: string;
  caseId?: number;
  take?: number;
};

export async function listCalls(filters: CallFilters = {}): Promise<CallRecord[]> {
  const { data } = await http.get<CallRecord[]>('/calls', {
    params: {
      direction: filters.direction || undefined,
      caseId: filters.caseId ?? undefined,
      take: filters.take ?? undefined,
    },
  });
  return data;
}

export async function startOutbound(caseId: number): Promise<{ id: number; phone: string; extension: string }> {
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

export function errorMessage(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const payload = error.response?.data as
      | { title?: string; detail?: string; errors?: Record<string, string[]> }
      | undefined;

    if (payload?.errors) {
      const first = Object.values(payload.errors).flat()[0];
      if (first) {
        return first;
      }
    }

    if (payload?.detail) {
      return payload.detail;
    }
    if (payload?.title) {
      return payload.title;
    }
    if (error.response?.status === 401) {
      return i18n.t('errors.notAuthenticated');
    }
    return error.message;
  }

  return error instanceof Error ? error.message : i18n.t('errors.unexpected');
}
