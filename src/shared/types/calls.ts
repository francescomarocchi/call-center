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
  answeredAtUtc?: string | null;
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
  answeredAtUtc?: string | null;
};

export type SocketStatus = 'connecting' | 'open' | 'closed';
