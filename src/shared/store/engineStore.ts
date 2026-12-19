import { createStore, type StoreApi } from 'zustand/vanilla';
import i18n from '../../i18n';
import { errorMessage } from '../api';
import { getToken, setToken } from '../lib/session';
import type {
  CallWaitingNotice,
  CallRecord,
  CaseFilters,
  CaseItem,
  IncomingCall,
  Me,
  OperatorPrompt,
  OutboundCall,
  RoutingAlert,
  SocketStatus,
  TelephonyStatus,
  Theme,
} from '../types';
import { ENDED_CALL_KEYS_LIMIT } from '../lib/constants';
import { isDevAuth } from '../lib/config';

type RealtimeMessage = {
  type?: string;
  me?: Me;
  status?: unknown;
  rawStatus?: unknown;
  answeredAtUtc?: string | null;
  call?: unknown;
  participantId?: number;
  interactionId?: string;
  recordId?: number;
  requestId?: string;
  id?: string;
  reason?: string;
  phone?: string;
  caseId?: number | null;
  detail?: string;
  atUtc?: string;
  durationSeconds?: number;
  externalRef?: string | null;
  firstName?: string | null;
  lastName?: string | null;
  taxCode?: string | null;
  prompt?: OperatorPrompt;
  ok?: boolean;
  error?: string;
};

export type PendingWrapUp = {
  caseId: number;
  callId: number | null;
  direction: 'Inbound' | 'Outbound';
  phone: string;
  endedAtUtc: string;
};

export type EngineState = {
  token: string | null;
  me: Me | null;
  meLoaded: boolean;
  cases: CaseItem[];
  loadingMe: boolean;
  loadingCases: boolean;
  error: string | null;
  socketStatus: SocketStatus;
  telephony: TelephonyStatus | null;
  incomingCall: IncomingCall | null;
  outboundCall: OutboundCall | null;
  hangingUp: boolean;
  callWaiting: CallWaitingNotice[];
  routingAlert: RoutingAlert | null;
  pendingWrapUp: PendingWrapUp | null;
  endedCallKeys: string[];
  callsRevision: number;
  companyRevision: number;
  theme: Theme;
  prompt: OperatorPrompt | null;
  promptBusy: boolean;
  promptError: string | null;

  init: () => Promise<void>;
  refreshMe: () => Promise<void>;
  signIn: (username: string, password: string) => Promise<void>;
  signOut: () => void;
  activate: (insuranceCode: string, extension: string) => Promise<void>;
  changeCompany: (insuranceCode: string) => Promise<void>;
  changeExtension: (extension: string) => Promise<void>;
  setPaused: (paused: boolean) => Promise<void>;
  loadCases: (filters: CaseFilters) => Promise<void>;
  assign: (caseId: number, operatorId: number | null) => Promise<void>;
  startOutbound: (caseItem: CaseItem) => Promise<void>;
  hangupCurrentCall: () => Promise<void>;
  linkCallCase: (caseId: number) => Promise<void>;
  clearError: () => void;
  clearPendingWrapUp: () => void;
  setSocketStatus: (status: SocketStatus) => void;
  handleRealtimeMessage: (message: unknown) => void;
  dismissAlert: () => void;
  dismissCallWaiting: (id: string) => Promise<void>;
  toggleTheme: () => void;
  answerPrompt: (value: string, caseId?: number | null) => Promise<boolean>;
};

export type EngineApi = {
  login: (username: string, password: string) => Promise<string>;
  getMe: () => Promise<Me | null>;
  activate: (insuranceCode: string, extension: string) => Promise<Me>;
  setCompany: (insuranceCode: string) => Promise<Me>;
  setExtension: (extension: string) => Promise<Me>;
  setPause: (paused: boolean) => Promise<{ me: Me; queueStatusUpdated: boolean }>;
  listCases: (filters: CaseFilters) => Promise<CaseItem[]>;
  assignCase: (caseId: number, operatorId: number | null) => Promise<CaseItem>;
  startOutbound: (caseId: number) => Promise<{ id: number; phone: string; extension: string }>;
  hangupCall: (
    kind: 'outbound' | 'inbound',
    id: string,
  ) => Promise<{ ok: boolean; dropped: number; warning: string | null }>;
  linkCallCase: (recordId: number, caseId: number) => Promise<CallRecord>;
  dismissCallWaiting: (id: string) => Promise<{ id: string; closed: boolean }>;
  answerPrompt: (
    requestId: string,
    value: string,
    caseId: number | null,
  ) => Promise<{ requestId: string; ok: boolean; answer: string | null; error: string | null }>;
};

export type EngineStoreDeps = {
  api: EngineApi;
  getTheme: () => Theme;
  applyTheme: (theme: Theme) => void;
};

export function createEngineStore({ api, getTheme, applyTheme }: EngineStoreDeps): StoreApi<EngineState> {
  // StrictMode invokes mount effects twice in development. Keep init() single-
  // flight so the double effect shares one getMe() request and one state update.
  let initPromise: Promise<void> | null = null;

  return createStore<EngineState>((set, get) => ({
    token: getToken(),
    me: null,
    meLoaded: false,
    cases: [],
    loadingMe: false,
    loadingCases: false,
    error: null,
    socketStatus: 'closed',
    telephony: null,
    incomingCall: null,
    outboundCall: null,
    hangingUp: false,
    callWaiting: [],
    routingAlert: null,
    pendingWrapUp: null,
    endedCallKeys: [],
    callsRevision: 0,
    companyRevision: 0,
    theme: getTheme(),
    prompt: null,
    promptBusy: false,
    promptError: null,

    init: () => {
      if (initPromise) {
        return initPromise;
      }

      initPromise = (async () => {
        if (!isDevAuth && !getToken()) {
          set({ meLoaded: true });
          return;
        }

        set({ loadingMe: true, error: null });
        try {
          const me = await api.getMe();
          set({ me, meLoaded: true });
        } catch (error) {
          set({ error: errorMessage(error), meLoaded: true });
        } finally {
          set({ loadingMe: false });
        }
      })().finally(() => {
        initPromise = null;
      });

      return initPromise;
    },

    refreshMe: async () => {
      try {
        const me = await api.getMe();
        set({ me });
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    signIn: async (username, password) => {
      set({ error: null });
      try {
        const token = await api.login(username, password);
        setToken(token);
        set({ token });
        await get().init();
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    signOut: () => {
      setToken(null);
      set({
        token: null,
        me: null,
        meLoaded: true,
        cases: [],
        error: null,
        socketStatus: 'closed',
        telephony: null,
        incomingCall: null,
        outboundCall: null,
        hangingUp: false,
        callWaiting: [],
        routingAlert: null,
        pendingWrapUp: null,
        endedCallKeys: [],
        prompt: null,
        promptBusy: false,
        promptError: null,
      });
    },

    activate: async (insuranceCode, extension) => {
      set({ error: null });
      try {
        const me = await api.activate(insuranceCode, extension);
        set({ me });
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    changeCompany: async (insuranceCode) => {
      set({ error: null });
      try {
        const me = await api.setCompany(insuranceCode);
        set({
          me,
          cases: [],
          companyRevision: get().companyRevision + 1,
          callsRevision: get().callsRevision + 1,
        });
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    changeExtension: async (extension) => {
      set({ error: null });
      try {
        const me = await api.setExtension(extension);
        set({ me });
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    setPaused: async (paused) => {
      set({ error: null });
      try {
        const response = await api.setPause(paused);
        set({
          me: response.me,
          error: response.queueStatusUpdated ? null : i18n.t('errors.pauseQueueStatus'),
        });
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    loadCases: async (filters) => {
      // Keep cached rows on screen while refreshing (stale-while-revalidate);
      // the full loading state is only for a truly empty queue.
      const loadingStarted = get().cases.length === 0;
      if (loadingStarted) {
        set({ loadingCases: true, error: null });
      } else if (get().error !== null) {
        set({ error: null });
      }
      try {
        const nextCases = await api.listCases(filters);
        if (JSON.stringify(get().cases) !== JSON.stringify(nextCases)) {
          set({ cases: nextCases });
        }
      } catch (error) {
        set({ error: errorMessage(error) });
      } finally {
        if (loadingStarted) {
          set({ loadingCases: false });
        }
      }
    },

    assign: async (caseId, operatorId) => {
      set({ error: null });
      try {
        const updated = await api.assignCase(caseId, operatorId);
        set({ cases: get().cases.map((item) => (item.id === caseId ? updated : item)) });
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    startOutbound: async (caseItem) => {
      set({ error: null });
      try {
        const response = await api.startOutbound(caseItem.id);
        set({
          outboundCall: {
            recordId: response.id,
            caseId: caseItem.id,
            externalRef: caseItem.externalRef,
            firstName: caseItem.firstName,
            lastName: caseItem.lastName,
            phone: response.phone,
            extension: response.extension,
            status: 'Dialing',
            startedAtUtc: new Date().toISOString(),
          },
          hangingUp: false,
          callsRevision: get().callsRevision + 1,
        });
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    hangupCurrentCall: async () => {
      if (get().hangingUp) {
        return;
      }

      const incoming = get().incomingCall;
      const outbound = get().outboundCall;
      let kind: 'inbound' | 'outbound';
      let id: string;

      if (incoming) {
        if (!incoming.interactionId) {
          set({ error: i18n.t('errors.noActiveCall') });
          return;
        }
        kind = 'inbound';
        id = incoming.interactionId;
      } else if (outbound) {
        kind = 'outbound';
        id = String(outbound.recordId);
      } else {
        return;
      }

      set({ error: null, hangingUp: true });
      try {
        const result = await api.hangupCall(kind, id);
        const stillActive =
          kind === 'inbound'
            ? get().incomingCall?.interactionId === id
            : get().outboundCall?.recordId === Number(id);
        if (result.warning && stillActive) {
          set({ error: result.warning });
        }
      } catch (error) {
        set({ error: errorMessage(error) });
      } finally {
        set({ hangingUp: false });
      }
    },

    clearError: () => set({ error: null }),

    clearPendingWrapUp: () => set({ pendingWrapUp: null }),

    linkCallCase: async (caseId) => {
      const incoming = get().incomingCall;
      if (!incoming || typeof incoming.recordId !== 'number') {
        set({ error: i18n.t('errors.noCallToLink') });
        return;
      }

      set({ error: null });
      try {
        const record = await api.linkCallCase(incoming.recordId, caseId);
        const current = get().incomingCall;
        const next: Partial<EngineState> = {
          callsRevision: get().callsRevision + 1,
        };

        if (current && current.recordId === record.id) {
          next.incomingCall = {
            ...current,
            caseId: record.caseId,
            externalRef: record.externalRef,
            firstName: record.firstName,
            lastName: record.lastName,
            taxCode: record.taxCode,
          };
        }

        set(next);
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    setSocketStatus: (socketStatus) => set({ socketStatus }),

    handleRealtimeMessage: (payload) => {
      if (!payload || typeof payload !== 'object') {
        return;
      }

      const message = payload as RealtimeMessage;

      switch (message.type) {
        case 'hello': {
          // Reconnect is authoritative: clear transient local state. The server
          // immediately re-sends pending incoming calls and prompts that are
          // still open; anything that ended while offline stays cleared.
          set({
            incomingCall: null,
            outboundCall: null,
            hangingUp: false,
            callWaiting: [],
            prompt: null,
            promptBusy: false,
            promptError: null,
            // Force the call tables to reload from the server on reconnect.
            callsRevision: get().callsRevision + 1,
            ...(message.me ? { me: message.me, meLoaded: true } : {})
          });
          break;
        }
        case 'me': {
          if (message.me) {
            set({ me: message.me, meLoaded: true });
          }
          break;
        }
        case 'telephony-status': {
          if (message.status && typeof message.status === 'object') {
            set({ telephony: message.status as TelephonyStatus });
          }
          break;
        }
        case 'call-state': {
          const callStatus = typeof message.status === 'string' ? message.status : null;
          if (!callStatus) {
            break;
          }

          const rawStatus =
            typeof message.rawStatus === 'string' && message.rawStatus
              ? message.rawStatus
              : null;

          // Every transition must refresh the server-rendered call tables.
          // This was missing, so rows only changed on call-ended.
          set({ callsRevision: get().callsRevision + 1 });

          const incoming = get().incomingCall;
          const matchesIncoming =
            incoming !== null &&
            ((message.participantId !== undefined && message.participantId === incoming.participantId) ||
              (message.interactionId !== undefined && message.interactionId === incoming.interactionId));

          if (matchesIncoming) {
            set({
              incomingCall: {
                ...incoming,
                status: callStatus,
                ...(rawStatus ? { rawStatus } : {}),
                ...(message.answeredAtUtc !== undefined
                  ? { answeredAtUtc: message.answeredAtUtc }
                  : {}),
              },
            });
            break;
          }

          if (message.recordId !== undefined) {
            const outbound = get().outboundCall;
            if (outbound && outbound.recordId === message.recordId) {
              set({
                outboundCall: {
                  ...outbound,
                  status: callStatus,
                  ...(rawStatus ? { rawStatus } : {}),
                  ...(message.answeredAtUtc !== undefined
                    ? { answeredAtUtc: message.answeredAtUtc }
                    : {}),
                },
              });
            }
          }
          break;
        }
        case 'incoming-call': {
          if (message.call && typeof message.call === 'object') {
            set({
              incomingCall: message.call as IncomingCall,
              hangingUp: false,
              routingAlert: null,
              callsRevision: get().callsRevision + 1,
            });
          }
          break;
        }
        case 'outbound-call': {
          if (message.call && typeof message.call === 'object') {
            set({
              outboundCall: message.call as OutboundCall,
              callsRevision: get().callsRevision + 1,
            });
          }
          break;
        }
        case 'call-waiting': {
          const notice = message.call as CallWaitingNotice | undefined;
          if (notice && typeof notice.id === 'string' && notice.id) {
            set({
              callWaiting: [
                ...get().callWaiting.filter((item) => item.id !== notice.id),
                notice,
              ].sort((a, b) => a.atUtc.localeCompare(b.atUtc)),
            });
          }
          break;
        }
        case 'call-waiting-closed': {
          if (typeof message.id === 'string' && message.id) {
            set({
              callWaiting: get().callWaiting.filter((item) => item.id !== message.id),
            });
          }
          break;
        }
        case 'call-case-linked': {
          const current = get().incomingCall;
          if (!current || message.recordId === undefined || current.recordId !== message.recordId) {
            break;
          }

          set({
            incomingCall: {
              ...current,
              caseId: message.caseId ?? null,
              externalRef: message.externalRef ?? null,
              firstName: message.firstName ?? null,
              lastName: message.lastName ?? null,
              taxCode: message.taxCode ?? null,
            },
            callsRevision: get().callsRevision + 1,
          });
          break;
        }
        case 'call-ended': {
          const incoming = get().incomingCall;
          const outbound = get().outboundCall;
          const next: Partial<EngineState> = {
            callsRevision: get().callsRevision + 1,
          };

          const matchesIncoming =
            incoming !== null &&
            ((message.participantId !== undefined && incoming.participantId === message.participantId) ||
              (message.interactionId !== undefined && incoming.interactionId === message.interactionId));
          const matchesOutbound =
            outbound !== null &&
            message.recordId !== undefined &&
            outbound.recordId === message.recordId;

          // The backend can emit more than one call-ended frame for the same
          // interaction (tracker, router, operator hangup). Keep all seen
          // identifiers so the wrap-up popup opens at most once.
          const eventKeys: string[] = [];
          if (typeof message.recordId === 'number') {
            eventKeys.push(`record:${message.recordId}`);
          }
          if (typeof message.interactionId === 'string') {
            eventKeys.push(`interaction:${message.interactionId}`);
          }
          if (typeof message.participantId === 'number') {
            eventKeys.push(`participant:${message.participantId}`);
          }
          const alreadyHandled = eventKeys.some((key) => get().endedCallKeys.includes(key));
          let pending: PendingWrapUp | null = null;

          if (matchesIncoming && incoming) {
            const caseId = message.caseId ?? incoming.caseId;
            if (caseId !== null && !alreadyHandled) {
              pending = {
                caseId,
                callId: message.recordId ?? incoming.recordId,
                direction: 'Inbound',
                phone: incoming.phone,
                endedAtUtc: message.atUtc ?? new Date().toISOString(),
              };
            }
            next.incomingCall = null;
            next.hangingUp = false;
          }

          if (matchesOutbound && outbound) {
            const caseId = outbound.caseId > 0 ? outbound.caseId : null;
            if (caseId !== null && !alreadyHandled) {
              pending = {
                caseId,
                callId: message.recordId ?? outbound.recordId,
                direction: 'Outbound',
                phone: outbound.phone,
                endedAtUtc: message.atUtc ?? new Date().toISOString(),
              };
            }
            next.outboundCall = null;
            next.hangingUp = false;
          }

          if (eventKeys.length > 0) {
            next.endedCallKeys = [...get().endedCallKeys, ...eventKeys].slice(
              -ENDED_CALL_KEYS_LIMIT,
            );
          }
          if (pending) {
            next.pendingWrapUp = pending;
          }

          set(next);
          break;
        }
        case 'operator-prompt': {
          if (message.prompt) {
            set({ prompt: message.prompt, promptBusy: false, promptError: null });
          }
          break;
        }
        case 'call-dismissed': {
          const current = get().incomingCall;
          const matches =
            current !== null &&
            ((message.interactionId !== undefined && current.interactionId === message.interactionId) ||
              (message.participantId !== undefined && current.participantId === message.participantId));

          if (matches) {
            set({ incomingCall: null, hangingUp: false });
          }
          break;
        }
        case 'operator-prompt-result': {
          const current = get().prompt;
          if (current && message.requestId === current.requestId) {
            set({
              promptBusy: false,
              promptError: message.ok
                ? null
                : (message.error ?? i18n.t('errors.invalidPromptResponse'))
            });
          }
          break;
        }
        case 'operator-prompt-closed': {
          const current = get().prompt;
          if (current && current.requestId === message.requestId) {
            set({ prompt: null, promptBusy: false, promptError: null });
          }
          break;
        }
        case 'routing-alert': {
          set({
            routingAlert: {
              reason: message.reason ?? 'UNKNOWN',
              phone: message.phone ?? '',
              caseId: message.caseId ?? null,
              detail: message.detail ?? '',
              atUtc: message.atUtc ?? new Date().toISOString(),
            },
          });
          break;
        }
        default:
          break;
      }
    },

    dismissAlert: () => set({ routingAlert: null }),

    dismissCallWaiting: async (id) => {
      set({ error: null });
      try {
        await api.dismissCallWaiting(id);
        set({ callWaiting: get().callWaiting.filter((item) => item.id !== id) });
      } catch (error) {
        set({ error: errorMessage(error) });
      }
    },

    toggleTheme: () => {
      const next: Theme = get().theme === 'darcula' ? 'light' : 'darcula';
      applyTheme(next);
      set({ theme: next });
    },

    answerPrompt: async (value, caseId = null) => {
      const current = get().prompt;
      if (!current || !value.trim()) {
        return false;
      }

      set({ promptBusy: true, promptError: null });
      try {
        const result = await api.answerPrompt(current.requestId, value.trim(), caseId);
        if (!result.ok) {
          set({
            promptBusy: false,
            promptError: result.error ?? i18n.t('errors.invalidPromptResponse'),
          });
          return false;
        }

        const latest = get().prompt;
        if (latest && latest.requestId === current.requestId) {
          set({ prompt: null, promptBusy: false, promptError: null });
        } else {
          set({ promptBusy: false });
        }
        return true;
      } catch (error) {
        set({ promptBusy: false, promptError: errorMessage(error) });
        return false;
      }
    },
  }));
}
