import { getData, http } from '../../shared/api';
import { API_LONG_TIMEOUT_MS } from '../../shared/lib/constants';
import type { Insurance } from '../../shared/types';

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
  return getData<QueueCatalog>('/telephony/queues', {
    timeout: API_LONG_TIMEOUT_MS,
  });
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

export type SettingsInsurance = Insurance;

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
  workshopMaxDistanceKm: number;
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
  workshopMaxDistanceKm: number;
  insurances: Array<{ id: number; contactPhone: string | null }>;
};

export async function getSettings(): Promise<AppSettings> {
  return getData<AppSettings>('/settings');
}

export async function updateSettings(payload: UpdateSettingsPayload): Promise<AppSettings> {
  const { data } = await http.put<AppSettings>('/settings', payload);
  return data;
}
