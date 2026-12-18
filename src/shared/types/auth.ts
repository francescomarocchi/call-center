export type Insurance = {
  id: number;
  code: string;
  name: string;
  contactPhone: string | null;
};

export type CallWindow = {
  enabled: boolean;
  startHour: number;
  endHour: number;
  timeZone: string;
};

export type Me = {
  id: number;
  displayName: string;
  email: string | null;
  extension: string | null;
  insurance: Insurance;
  callWindow: CallWindow;
  callbackReminderMinutes: number;
  callbackWarningMinutes: number;
  callbackUrgentMinutes: number;
  callbackBannerRefreshSeconds: number;
  callbackReminderRefreshSeconds: number;
  agendaRefreshSeconds: number;
  caseSearchMinChars: number;
  defaultMaxAttempts: number;
  isPaused: boolean;
  pausedAtUtc: string | null;
  isActive: boolean;
};
