import i18n, { getLocale } from '../../i18n';
import {
  DAYS_IN_WEEK,
  MINUTES_PER_HOUR,
  MS_PER_DAY,
  MS_PER_MINUTE,
} from './constants';

const STATUS_KEYS: Record<string, string> = {
  New: 'labels.status.new',
  Assigned: 'labels.status.assigned',
  InProgress: 'labels.status.inProgress',
  Closed: 'labels.status.closed',
};

const PRIORITY_KEYS: Record<string, string> = {
  Low: 'labels.priority.low',
  Normal: 'labels.priority.normal',
  High: 'labels.priority.high',
};

const CALL_STATUS_KEYS: Record<string, string> = {
  Dialing: 'labels.callStatus.dialing',
  Ringing: 'labels.callStatus.ringing',
  Active: 'labels.callStatus.active',
  Held: 'labels.callStatus.held',
  Ended: 'labels.callStatus.ended',
  Failed: 'labels.callStatus.failed',
};

const CALL_DISPOSITION_KEYS: Record<string, string> = {
  Answered: 'labels.disposition.answered',
  Rejected: 'labels.disposition.rejected',
  Busy: 'labels.disposition.busy',
  Missed: 'labels.disposition.missed',
  Abandoned: 'labels.disposition.abandoned',
  Voicemail: 'labels.disposition.voicemail',
  Failed: 'labels.disposition.failed',
  Unknown: 'labels.disposition.unknown',
};

const DIRECTION_KEYS: Record<string, string> = {
  Outbound: 'labels.direction.outbound',
  Inbound: 'labels.direction.inbound',
};

const CASE_STATE_KEYS: Record<string, string> = {
  NewContact: 'labels.caseState.newContact',
  ToCallBack: 'labels.caseState.toCallBack',
  Channeled: 'labels.caseState.channeled',
  NotChanneled: 'labels.caseState.notChanneled',
  NotChannelable: 'labels.caseState.notChannelable',
};

const CLAIM_STATUS_KEYS: Record<string, string> = {
  NotOpen: 'labels.claimStatus.notOpen',
  Open: 'labels.claimStatus.open',
};

const CALLBACK_KIND_KEYS: Record<string, string> = {
  Agreed: 'labels.callbackKind.agreed',
  Mine: 'labels.callbackKind.mine',
};

const OUTCOME_KEYS: Record<string, string> = {
  Channeled: 'labels.outcome.channeled',
  NotChanneled: 'labels.outcome.notChanneled',
  NotChannelable: 'labels.outcome.notChannelable',
};

const CALL_SUMMARY_KEYS: Record<string, string> = {
  DecisionTaken: 'labels.callSummary.decisionTaken',
  CallbackAgreed: 'labels.callSummary.callbackAgreed',
  NotReached: 'labels.callSummary.notReached',
};

const NOTE_VISIBILITY_KEYS: Record<string, string> = {
  Internal: 'labels.noteVisibility.internal',
  External: 'labels.noteVisibility.external',
};

function labelFrom(
  keys: Record<string, string>,
  value: string | null | undefined,
  fallback = i18n.t('common.dash'),
): string {
  if (!value) {
    return fallback;
  }
  return keys[value] ? i18n.t(keys[value]) : value;
}

export function statusLabel(value: string | null | undefined): string {
  return labelFrom(STATUS_KEYS, value);
}

export function priorityLabel(value: string | null | undefined): string {
  return labelFrom(PRIORITY_KEYS, value);
}

export function callStatusLabel(value: string | null | undefined): string {
  return labelFrom(CALL_STATUS_KEYS, value);
}

export function callDispositionLabel(value: string | null | undefined): string {
  return labelFrom(CALL_DISPOSITION_KEYS, value);
}

export function directionLabel(value: string | null | undefined): string {
  return labelFrom(DIRECTION_KEYS, value);
}

export function caseStateLabel(value: string | null | undefined): string {
  return labelFrom(CASE_STATE_KEYS, value);
}

export function claimStatusLabel(value: string | null | undefined): string {
  return labelFrom(CLAIM_STATUS_KEYS, value);
}

export function callbackKindLabel(value: string | null | undefined): string {
  return labelFrom(CALLBACK_KIND_KEYS, value);
}

export function outcomeLabel(value: string | null | undefined): string {
  return labelFrom(OUTCOME_KEYS, value);
}

export function callSummaryLabel(value: string | null | undefined): string {
  return labelFrom(CALL_SUMMARY_KEYS, value);
}

export function noteVisibilityLabel(value: string | null | undefined): string {
  return labelFrom(NOTE_VISIBILITY_KEYS, value, i18n.t('labels.noteVisibility.internal'));
}

export function formatDate(value: string | null | undefined): string {
  if (!value) {
    return i18n.t('common.dash');
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }
  return new Intl.DateTimeFormat(getLocale(), { dateStyle: 'medium' }).format(date);
}

export function formatDateTime(value: string | null | undefined): string {
  if (!value) {
    return i18n.t('common.dash');
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }
  return new Intl.DateTimeFormat(getLocale(), {
    dateStyle: 'short',
    timeStyle: 'short',
  }).format(date);
}

export function formatDuration(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined) {
    return i18n.t('common.dash');
  }
  const total = Math.max(0, seconds);
  const minutes = Math.floor(total / MINUTES_PER_HOUR);
  const rest = total % MINUTES_PER_HOUR;
  return `${minutes}:${String(rest).padStart(2, '0')}`;
}

export function formatTime(value: string | null | undefined): string {
  if (!value) {
    return i18n.t('common.dash');
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }
  return new Intl.DateTimeFormat(getLocale(), {
    hour: '2-digit',
    minute: '2-digit',
  }).format(date);
}

/** "Oggi 17:00", "Domani", "Tra 2 giorni", "Scaduta 1 giorno fa". */
export function formatDue(value: string | null | undefined): string {
  if (!value) {
    return i18n.t('common.dash');
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }

  const startOfDay = (input: Date) =>
    new Date(input.getFullYear(), input.getMonth(), input.getDate()).getTime();
  const days = Math.round((startOfDay(date) - startOfDay(new Date())) / MS_PER_DAY);
  const time = formatTime(value);

  if (days === 0) {
    return i18n.t('time.today', { time });
  }
  if (days === 1) {
    return i18n.t('time.tomorrow');
  }
  if (days === -1) {
    return i18n.t('time.yesterday');
  }
  if (days > 1 && days <= DAYS_IN_WEEK) {
    return i18n.t('time.inDays', { count: days });
  }
  if (days < -1) {
    return i18n.t('time.overdueDays', { count: Math.abs(days) });
  }
  return new Intl.DateTimeFormat(getLocale(), { day: '2-digit', month: '2-digit' }).format(date);
}

/** Short hint for the callback banner ("tra 5 min", "in ritardo di 2 min"). */
export function callbackHint(value: string | null | undefined): string {
  if (!value) {
    return '';
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return '';
  }
  const minutes = Math.round((date.getTime() - Date.now()) / MS_PER_MINUTE);
  if (minutes <= -MINUTES_PER_HOUR) {
    const hours = Math.round(Math.abs(minutes) / MINUTES_PER_HOUR);
    return i18n.t('time.lateHours', { count: hours });
  }
  if (minutes < 0) {
    return i18n.t('time.lateMinutes', { count: Math.abs(minutes) });
  }
  if (minutes <= 1) {
    return i18n.t('time.now');
  }
  if (minutes < MINUTES_PER_HOUR) {
    return i18n.t('time.inMinutes', { count: minutes });
  }
  const hours = Math.round(minutes / MINUTES_PER_HOUR);
  return i18n.t('time.inHours', { count: hours });
}
