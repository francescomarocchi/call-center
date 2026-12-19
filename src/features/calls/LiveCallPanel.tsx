import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { callStatusLabel } from '../../shared/lib/labels';
import type { IncomingCall, OutboundCall } from '../../shared/types';

type Props = {
  incomingCall: IncomingCall | null;
  outboundCall: OutboundCall | null;
  currentCaseId: number | null;
  accepted: boolean;
  onAccept: () => void;
  onOpenCase: (caseId: number) => void;
  onFindCase: () => void;
};

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function formatTalkTime(totalSeconds: number): string {
  const seconds = Math.max(0, totalSeconds);
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  const rest = seconds % 60;
  return hours > 0 ? `${hours}:${pad(minutes)}:${pad(rest)}` : `${pad(minutes)}:${pad(rest)}`;
}

function parseTimestamp(value: string | null | undefined): number | null {
  if (!value) {
    return null;
  }
  const parsed = Date.parse(value);
  return Number.isFinite(parsed) ? parsed : null;
}

function useTalkTimer(
  answeredAtUtc: string | null | undefined,
  isTalking: boolean,
  callKey: string,
): number {
  const [fallbackStart, setFallbackStart] = useState<{ key: string; at: number } | null>(null);
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    if (!isTalking) {
      setFallbackStart(null);
      return;
    }
    setFallbackStart((current) =>
      current?.key === callKey ? current : { key: callKey, at: Date.now() },
    );
  }, [isTalking, callKey]);

  useEffect(() => {
    if (!isTalking) {
      return;
    }
    setNow(Date.now());
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [isTalking, callKey]);

  if (!isTalking) {
    return 0;
  }

  const backendStart = parseTimestamp(answeredAtUtc);
  const startedAt =
    backendStart ?? (fallbackStart?.key === callKey ? fallbackStart.at : null);
  if (startedAt === null) {
    return 0;
  }
  return Math.max(0, Math.floor((now - startedAt) / 1000));
}

export function LiveCallPanel({
  incomingCall,
  outboundCall,
  currentCaseId,
  accepted,
  onAccept,
  onOpenCase,
  onFindCase,
}: Props) {
  const { t } = useTranslation();

  if (!incomingCall && !outboundCall) {
    return null;
  }

  const isInbound = incomingCall !== null;
  const call = incomingCall ?? outboundCall!;
  const caseId = isInbound
    ? incomingCall.caseId
    : outboundCall!.caseId > 0
      ? outboundCall!.caseId
      : null;
  const hasCase = caseId !== null;
  const isTalking = call.status === 'Active' || call.status === 'Held';
  const onTargetCase = hasCase && caseId === currentCaseId;
  const hideExpandedAction = onTargetCase && (!isInbound || isTalking || accepted);
  const hasAction = isInbound || hasCase;
  const callKey = isInbound
    ? incomingCall.interactionId ??
      (incomingCall.recordId !== null
        ? `record:${incomingCall.recordId}`
        : `${incomingCall.phone}:${incomingCall.atUtc}`)
    : `record:${outboundCall!.recordId}`;
  const talkSeconds = useTalkTimer(call.answeredAtUtc, isTalking, callKey);
  const talkTime = formatTalkTime(talkSeconds);

  const actionLabel = isInbound
    ? !hasCase
      ? t('shell.incoming.lookupCase')
      : isTalking || accepted
        ? t('shell.incoming.openCase')
        : t('shell.incomingPopup.acceptAndOpen')
    : t('shell.incoming.openCase');
  const kicker = isTalking
    ? t('shell.incomingPopup.inCall')
    : isInbound
      ? t('shell.incoming.title')
      : t('shell.callBanner.outgoing');
  const hint =
    isTalking || !isInbound
      ? t('shell.incomingPopup.onExtension', {
          extension: call.extension || t('common.dash'),
        })
      : t('shell.incomingPopup.answerHint');
  const fullName = [call.firstName, call.lastName].filter(Boolean).join(' ').trim();
  const displayName =
    fullName || (isInbound ? incomingCall.callerName : null) || call.phone;
  const reference = hasCase ? call.externalRef ?? `#${caseId}` : null;

  function handleAction() {
    if (!isInbound) {
      if (caseId !== null) {
        onOpenCase(caseId);
      }
      return;
    }
    if (!hasCase) {
      onFindCase();
      return;
    }
    onAccept();
  }

  return (
    <section
      className={`cc-live-call${isTalking ? ' is-talking' : ''}${
        hideExpandedAction ? ' has-no-action' : ''
      }`}
      role={isTalking ? 'region' : 'alert'}
      aria-live={isTalking ? 'off' : 'assertive'}
      aria-label={kicker}
    >
      <div className="cc-live-call-head">
        <span className="cc-live-call-kicker">
          <span className="cc-live-call-dot" aria-hidden="true" />
          {kicker}
        </span>
        <span className="cc-live-call-status">
          {callStatusLabel(call.status)}
        </span>
      </div>

      <strong className="cc-live-call-name">{displayName}</strong>
      {displayName !== call.phone ? (
        <span className="cc-live-call-phone cc-mono">{call.phone}</span>
      ) : null}

      {isTalking ? (
        <div className="cc-live-call-timer">
          <span className="cc-live-call-timer-label">
            {t('shell.incomingPopup.talkTime')}
          </span>
          <strong className="cc-live-call-timer-value cc-mono">{talkTime}</strong>
        </div>
      ) : null}

      <span className="cc-live-call-case">
        {reference
          ? t('shell.incoming.caseRef', { ref: reference })
          : t('shell.incomingPopup.noCase')}
      </span>

      {hasAction ? (
        <button
          type="button"
          className="cc-live-call-accept"
          onClick={handleAction}
          aria-label={actionLabel}
          title={`${actionLabel} · ${hint}`}
        >
          {isInbound ? <PhoneIncomingIcon /> : <PhoneOutgoingIcon />}
          <span className="cc-live-call-accept-label">{actionLabel}</span>
        </button>
      ) : null}

      <span className="cc-live-call-hint">{hint}</span>

      {isTalking ? (
        <span className="cc-live-call-compact-time cc-mono" aria-hidden="true">
          {talkTime}
        </span>
      ) : null}
    </section>
  );
}

function PhoneIncomingIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="16"
      height="16"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <polyline points="16 2 16 8 22 8" />
      <line x1="23" x2="16" y1="1" y2="8" />
      <path d="M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92Z" />
    </svg>
  );
}

function PhoneOutgoingIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="16"
      height="16"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <polyline points="15 3 21 3 21 9" />
      <line x1="10" x2="21" y1="14" y2="3" />
      <path d="M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92Z" />
    </svg>
  );
}
