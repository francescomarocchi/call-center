import axios from 'axios';
import i18n from '../../i18n';
import { http, dedupedGet, getData } from '../../shared/api';
import { engineConfig } from '../../shared/lib/config';
import type { Insurance, Me } from '../../shared/types';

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
  const response = await dedupedGet<Me>('/me', {
    validateStatus: (status) => status === 200 || status === 404,
  });
  return response.status === 200 ? response.data : null;
}

/** Initial state snapshot; lets a future notification transport resync without socket replay. */
export async function getRealtimeSnapshot(): Promise<unknown[]> {
  const data = await getData<{ messages: unknown[] }>('/me/realtime-snapshot');
  return data.messages;
}

export async function listInsurances(): Promise<Insurance[]> {
  return getData<Insurance[]>('/insurances');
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

export async function setCompany(insuranceCode: string): Promise<Me> {
  const { data } = await http.put<Me>('/me/company', { insuranceCode });
  return data;
}
