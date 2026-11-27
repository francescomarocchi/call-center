import { useTranslation } from 'react-i18next';
import type { IncomingCall, OutboundCall } from './types';

type Props = {
  incomingCall: IncomingCall | null;
  outboundCall: OutboundCall | null;
  currentCaseId: number | null;
  onLookup: () => void;
};

type BannerCall = {
  key: string;
  direction: 'Inbound' | 'Outbound';
  name: string;
  phone: string;
  caseId: number | null;
  externalRef: string | null;
  status: string;
};

function fullName(firstName: string | null, lastName: string | null): string {
  return [firstName, lastName].filter(Boolean).join(' ').trim();
}

export function ActiveCallBanner({
  incomingCall,
  outboundCall,
  currentCaseId,
  onLookup,
}: Props) {
  const { t } = useTranslation();
  const calls: BannerCall[] = [];

  if (incomingCall) {
    calls.push({
      key: `in:${incomingCall.interactionId ?? incomingCall.recordId ?? incomingCall.phone}`,
      direction: 'Inbound',
      name:
        fullName(incomingCall.firstName, incomingCall.lastName) ||
        incomingCall.callerName ||
        incomingCall.phone,
      phone: incomingCall.phone,
      caseId: incomingCall.caseId,
      externalRef: incomingCall.externalRef,
      status: incomingCall.rawStatus || incomingCall.status,
    });
  }

  if (outboundCall) {
    calls.push({
      key: `out:${outboundCall.recordId}`,
      direction: 'Outbound',
      name: fullName(outboundCall.firstName, outboundCall.lastName) || outboundCall.phone,
      phone: outboundCall.phone,
      caseId: outboundCall.caseId > 0 ? outboundCall.caseId : null,
      externalRef: outboundCall.externalRef,
      status: outboundCall.rawStatus || outboundCall.status,
    });
  }

  if (calls.length === 0) {
    return null;
  }

  return (
    <>
      {calls.map((call) => {
        const showOpenCase = call.caseId !== null && call.caseId !== currentCaseId;
        const showLookup = call.caseId === null && call.direction === 'Inbound';
        const hasActions = showOpenCase || showLookup;

        return (
          <div
            key={call.key}
            className={`cc-call-banner ${
              call.direction === 'Outbound' ? 'is-outbound' : 'is-incoming'
            }`}
            role="status"
          >
            <span className="cc-dot" aria-hidden="true" />
            <div className="cc-call-banner-main">
              <strong>
                {t(
                  call.direction === 'Inbound'
                    ? 'shell.incoming.title'
                    : 'shell.callBanner.outgoing',
                )}{' '}
                · {call.name}
              </strong>
              <span>
                {call.phone}
                {call.caseId !== null
                  ? ` · ${t('shell.incoming.caseRef', {
                      ref: call.externalRef ?? `#${call.caseId}`,
                    })}`
                  : ` · ${t('shell.incoming.unknownNumber')}`}
              </span>
            </div>
            <div className="cc-call-status">
              <span className="cc-pill">{t('shell.callBanner.status')}</span>
              <strong>{call.status || t('common.dash')}</strong>
            </div>
            {hasActions ? (
              <div className="cc-call-banner-actions">
                {showOpenCase ? (
                  <a className="cc-primary cc-small" href={`#/cases/${call.caseId}`}>
                    {t('shell.incoming.openCase')}
                  </a>
                ) : (
                  <button
                    type="button"
                    className="cc-primary cc-small"
                    onClick={onLookup}
                  >
                    {t('shell.incoming.lookupCase')}
                  </button>
                )}
              </div>
            ) : null}
          </div>
        );
      })}
    </>
  );
}
