import {
  DEFAULT_CALLBACK_URGENT_MINUTES,
  DEFAULT_CALLBACK_WARNING_MINUTES,
  MS_PER_MINUTE,
} from '../../shared/lib/constants';
import type { CaseItem, Me } from '../../shared/types';

export type CallbackThresholds = {
  warningMinutes: number;
  urgentMinutes: number;
};

export const DEFAULT_CALLBACK_THRESHOLDS: CallbackThresholds = {
  warningMinutes: DEFAULT_CALLBACK_WARNING_MINUTES,
  urgentMinutes: DEFAULT_CALLBACK_URGENT_MINUTES,
};

export type CallbackUrgency = 'calm' | 'soon' | 'urgent' | 'overdue';
export type AgendaUrgency = 'empty' | CallbackUrgency;

export function thresholdsFromMe(
  me: Pick<Me, 'callbackWarningMinutes' | 'callbackUrgentMinutes'> | null | undefined,
): CallbackThresholds {
  const warning = Math.max(0, me?.callbackWarningMinutes ?? DEFAULT_CALLBACK_THRESHOLDS.warningMinutes);
  const urgent = Math.max(0, me?.callbackUrgentMinutes ?? DEFAULT_CALLBACK_THRESHOLDS.urgentMinutes);
  return {
    warningMinutes: warning,
    urgentMinutes: Math.min(urgent, warning),
  };
}

export function callbackTime(item: CaseItem): number | null {
  if (!item.callbackAtUtc) {
    return null;
  }
  const value = new Date(item.callbackAtUtc).getTime();
  return Number.isNaN(value) ? null : value;
}

export function urgencyForTime(
  at: number | null,
  now: number,
  thresholds: CallbackThresholds = DEFAULT_CALLBACK_THRESHOLDS,
): CallbackUrgency {
  if (at === null) {
    return 'calm';
  }
  if (at < now) {
    return 'overdue';
  }
  if (at - now <= thresholds.urgentMinutes * MS_PER_MINUTE) {
    return 'urgent';
  }
  if (at - now <= thresholds.warningMinutes * MS_PER_MINUTE) {
    return 'soon';
  }
  return 'calm';
}

export function callbackUrgency(
  value: string | null | undefined,
  now: number,
  thresholds: CallbackThresholds = DEFAULT_CALLBACK_THRESHOLDS,
): CallbackUrgency {
  if (!value) {
    return 'calm';
  }
  const at = new Date(value).getTime();
  return urgencyForTime(Number.isNaN(at) ? null : at, now, thresholds);
}

export function agendaUrgency(
  items: CaseItem[],
  now: number,
  thresholds: CallbackThresholds = DEFAULT_CALLBACK_THRESHOLDS,
): AgendaUrgency {
  const times = items
    .map(callbackTime)
    .filter((value): value is number => value !== null)
    .sort((a, b) => a - b);

  if (times.length === 0) {
    return 'empty';
  }
  return urgencyForTime(times[0], now, thresholds);
}

/** Nearest callback for each kind, at most two banners. */
export function nearestCallbacks(items: CaseItem[]): CaseItem[] {
  const nearest = new Map<string, CaseItem>();
  for (const item of items) {
    const kind = item.callbackKind === 'Agreed' ? 'Agreed' : 'Mine';
    const current = nearest.get(kind);
    if (current === undefined) {
      nearest.set(kind, item);
      continue;
    }
    const at = callbackTime(item) ?? Number.MAX_SAFE_INTEGER;
    const currentAt = callbackTime(current) ?? Number.MAX_SAFE_INTEGER;
    if (at < currentAt) {
      nearest.set(kind, item);
    }
  }

  return [...nearest.values()].sort((a, b) => {
    const left = callbackTime(a) ?? Number.MAX_SAFE_INTEGER;
    const right = callbackTime(b) ?? Number.MAX_SAFE_INTEGER;
    return left - right;
  });
}
