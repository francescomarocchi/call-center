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

export type CaseItem = {
  id: number;
  externalRef: string | null;
  firstName: string;
  lastName: string;
  taxCode: string | null;
  birthDate: string | null;
  phone: string;
  email: string | null;
  address: string | null;
  status: string;
  priority: string;
  state: string;
  claimStatus: string;
  claimNumber: string | null;
  claimLevel: number;
  claimType: string | null;
  plate: string | null;
  attemptCount: number;
  callbackId: number | null;
  callbackAtUtc: string | null;
  callbackKind: string | null;
  callbackNote: string | null;
  dueAtUtc: string | null;
  workshopName: string | null;
  workshopDistanceKm: number | null;
  lockedByOperatorId: number | null;
  lockedByOperatorName: string | null;
  lockedAtUtc: string | null;
  outcome: string | null;
  outcomeSubstate: string | null;
  appointmentAtUtc: string | null;
  insuranceCode: string;
  assignedOperatorId: number | null;
  assignedOperatorName: string | null;
  createdAtUtc: string;
};

export type CaseNote = {
  id: number;
  caseId: number;
  body: string;
  visibility: string;
  authorOperatorId: number;
  authorName: string | null;
  createdAtUtc: string;
};

export type TelephonyStatus = {
  enabled: boolean;
  connected: boolean;
  appDn: string;
  extension: string;
  lastError: string | null;
  updatedAtUtc: string;
};

export type IncomingCall = {
  participantId: number;
  callId: number;
  phone: string;
  callerName: string;
  did: string;
  status: string;
  rawStatus?: string | null;
  atUtc: string;
  caseId: number | null;
  externalRef: string | null;
  firstName: string | null;
  lastName: string | null;
  taxCode: string | null;
  operatorId: number;
  operatorName: string;
  extension: string;
  reason: string;
  interactionId: string | null;
  recordId: number | null;
};

export type RoutingAlert = {
  reason: string;
  phone: string;
  caseId: number | null;
  detail: string;
  atUtc: string;
};

export type CallWaitingNotice = {
  id: string;
  phone: string;
  callerName: string | null;
  caseId: number | null;
  externalRef: string | null;
  firstName: string | null;
  lastName: string | null;
  taxCode: string | null;
  caseStatus: string | null;
  queueDn: string | null;
  handledByExtension: string | null;
  handledByName: string | null;
  operatorId: number;
  atUtc: string;
  historyId: string | null;
};

export type CallRecord = {
  id: number;
  caseId: number | null;
  externalRef: string | null;
  firstName: string | null;
  lastName: string | null;
  taxCode: string | null;
  phone: string;
  direction: 'Inbound' | 'Outbound' | string;
  status: string;
  disposition?: string | null;
  summary?: string | null;
  summaryReason?: string | null;
  summaryNote?: string | null;
  operatorName: string | null;
  extension: string;
  startedAtUtc: string;
  answeredAtUtc: string | null;
  endedAtUtc: string | null;
  durationSeconds: number | null;
  queueWaitSeconds?: number | null;
  ringSeconds?: number | null;
  talkSeconds?: number | null;
  queueDn?: string | null;
  terminationReason?: string | null;
  threeCxHistoryId?: string | null;
  error: string | null;
};

export type OutboundCall = {
  recordId: number;
  caseId: number;
  externalRef: string | null;
  firstName: string | null;
  lastName: string | null;
  phone: string;
  extension: string;
  status: string;
  rawStatus?: string | null;
  startedAtUtc: string;
};

export type SocketStatus = 'connecting' | 'open' | 'closed';

export type PromptOption = {
  value: string;
  label: string;
};

export type OperatorPrompt = {
  requestId: string;
  title: string;
  question: string;
  options: PromptOption[];
  allowCustom: boolean;
  createdAt: string;
  expiresAt: string;
  meta?: Record<string, unknown> | null;
};
