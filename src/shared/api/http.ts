import axios, { type AxiosRequestConfig, type AxiosResponse } from 'axios';
import { engineConfig, isDevAuth } from '../lib/config';
import { API_TIMEOUT_MS } from '../lib/constants';
import { getToken } from '../lib/session';

export const http = axios.create({ baseURL: engineConfig.apiBaseUrl, timeout: API_TIMEOUT_MS });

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

// Concurrent identical GETs (React StrictMode's double effect invocation,
// several components loading the same lookup, etc.) share one network request.
// The entry is removed as soon as the request settles, so an explicit refresh
// afterwards always starts a fresh request. Mutations clear the map so a GET
// started before a write can never be reused as the post-write refresh.
const inFlightGets = new Map<string, Promise<AxiosResponse<unknown>>>();

http.interceptors.response.use(
  (response) => {
    if (response.config.method?.toUpperCase() !== 'GET') {
      inFlightGets.clear();
    }
    return response;
  },
  (error) => {
    if (axios.isAxiosError(error) && error.config?.method?.toUpperCase() !== 'GET') {
      inFlightGets.clear();
    }
    return Promise.reject(error);
  },
);

function stableParams(value: unknown): string {
  if (value === null || value === undefined) {
    return '';
  }
  if (Array.isArray(value)) {
    return `[${value.map(stableParams).join(',')}]`;
  }
  if (value instanceof Date) {
    return JSON.stringify(value.toISOString());
  }
  if (typeof value === 'object') {
    const record = value as Record<string, unknown>;
    return `{${Object.keys(record)
      .filter((key) => record[key] !== undefined)
      .sort()
      .map((key) => `${JSON.stringify(key)}:${stableParams(record[key])}`)
      .join(',')}}`;
  }
  return JSON.stringify(value);
}

function authIdentity(): string {
  const token = getToken();
  if (token) {
    return `bearer:${token}`;
  }
  if (isDevAuth) {
    return `dev:${engineConfig.devUser}`;
  }
  return 'anonymous';
}

function getRequestKey(url: string, config?: AxiosRequestConfig): string {
  return [
    'GET',
    url,
    stableParams(config?.params),
    authIdentity(),
    config?.timeout ?? '',
    config?.validateStatus ? 'custom-status' : '',
  ].join('|');
}

export function dedupedGet<T>(
  url: string,
  config?: AxiosRequestConfig,
): Promise<AxiosResponse<T>> {
  const key = getRequestKey(url, config);
  const existing = inFlightGets.get(key);
  if (existing) {
    return existing as Promise<AxiosResponse<T>>;
  }

  let tracked: Promise<AxiosResponse<T>>;
  tracked = http.get<T>(url, config).finally(() => {
    if (inFlightGets.get(key) === tracked) {
      inFlightGets.delete(key);
    }
  });
  inFlightGets.set(key, tracked as Promise<AxiosResponse<unknown>>);
  return tracked;
}

export async function getData<T>(url: string, config?: AxiosRequestConfig): Promise<T> {
  const { data } = await dedupedGet<T>(url, config);
  return data;
}
