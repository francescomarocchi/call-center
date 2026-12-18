import i18n from '../../i18n';
import type { CallWindow } from '../types';

/**
 * Calls are allowed only inside the configured window. The backend enforces
 * the same values; the UI uses them to explain the block before the click.
 */
export function isCallWindowOpen(
  callWindow: CallWindow | null | undefined,
  now = new Date(),
): boolean {
  if (!callWindow || !callWindow.enabled) {
    return true;
  }

  const hour = currentHourInTimeZone(callWindow.timeZone, now);
  return hour >= callWindow.startHour && hour < callWindow.endHour;
}

export function callWindowLabel(callWindow: CallWindow | null | undefined): string {
  if (!callWindow) {
    return i18n.t('common.dash');
  }
  return `${callWindow.startHour}:00–${callWindow.endHour}:00`;
}

export function currentHourInTimeZone(timeZone: string, date = new Date()): number {
  try {
    const parts = new Intl.DateTimeFormat('en-GB', {
      timeZone,
      hour: '2-digit',
      hour12: false,
    }).formatToParts(date);
    const raw = Number(parts.find((part) => part.type === 'hour')?.value ?? NaN);
    if (!Number.isNaN(raw)) {
      return raw === 24 ? 0 : raw;
    }
  } catch {
    // Unknown time zone: fall back to the browser clock.
  }
  return date.getHours();
}
