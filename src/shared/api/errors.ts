import axios from 'axios';
import i18n from '../../i18n';

export function errorStatus(error: unknown): number | null {
  return axios.isAxiosError(error) ? (error.response?.status ?? null) : null;
}

export function errorCode(error: unknown): string | null {
  if (!axios.isAxiosError(error)) {
    return null;
  }
  const payload = error.response?.data as { code?: string } | undefined;
  return typeof payload?.code === 'string' ? payload.code : null;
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
