import { useTranslation } from 'react-i18next';
import { callStatusLabel } from '../../shared/lib/labels';
import type { IncomingCall, OutboundCall } from '../../shared/types';

type Props = {
  incomingCall: IncomingCall | null;
  outboundCall: OutboundCall | null;
  currentCaseId: number | null;
  onLookup: () => void;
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

  return (
    <>
      {incomingCall ? (
        <IncomingCallHero
          incomingCall={incomingCall}
          currentCaseId={currentCaseId}
          onLookup={onLookup}
        />
      ) : null}

      {outboundCall ? (
        <div className="cc-call-banner is-outbound" role="status">
          <span className="cc-dot" aria-hidden="true" />
          <div className="cc-call-banner-main">
            <strong>
              {t('shell.callBanner.outgoing')} ·{' '}
              {fullName(outboundCall.firstName, outboundCall.lastName) || outboundCall.phone}
            </strong>
            <span>
              <span className="cc-mono">{outboundCall.phone}</span>
              {outboundCall.caseId > 0
                ? ` · ${t('shell.incoming.caseRef', {
                    ref: outboundCall.externalRef ?? `#${outboundCall.caseId}`,
                  })}`
                : ''}
            </span>
          </div>
          <div className="cc-call-status">
            <span className="cc-pill">{t('shell.callBanner.status')}</span>
            <strong>{outboundCall.rawStatus || outboundCall.status || t('common.dash')}</strong>
          </div>
          {outboundCall.caseId > 0 && outboundCall.caseId !== currentCaseId ? (
            <div className="cc-call-banner-actions">
              <a className="cc-primary cc-small" href={`#/cases/${outboundCall.caseId}`}>
                {t('shell.incoming.openCase')}
              </a>
            </div>
          ) : null}
        </div>
      ) : null}
    </>
  );
}

function IncomingCallHero({
  incomingCall,
  currentCaseId,
  onLookup,
}: {
  incomingCall: IncomingCall;
  currentCaseId: number | null;
  onLookup: () => void;
}) {
  const { t } = useTranslation();
  const name =
    fullName(incomingCall.firstName, incomingCall.lastName) ||
    incomingCall.callerName ||
    incomingCall.phone;
  const reference =
    incomingCall.externalRef ??
    (incomingCall.caseId !== null ? `#${incomingCall.caseId}` : null);
  const showOpenCase =
    incomingCall.caseId !== null && incomingCall.caseId !== currentCaseId;
  const showLookup = incomingCall.caseId === null;
  const hasAction = showOpenCase || showLookup;

  return (
    <div className="cc-call-banner is-incoming" role="alert" aria-live="assertive">
      <span className="cc-dot" aria-hidden="true" />
      <div className="cc-call-banner-main">
        <span className="cc-incoming-kicker">{t('shell.incoming.title')}</span>
        <strong className="cc-incoming-headline">
          {t('shell.incoming.heroTitle', { phone: incomingCall.phone })}
        </strong>
        <span className="cc-incoming-subtitle">{t('shell.incoming.heroSubtitle')}</span>
        <span className="cc-incoming-details">
          {name}
          {reference
            ? ` · ${t('shell.incoming.caseRef', { ref: reference })}`
            : ` · ${t('shell.incoming.unknownNumber')}`}
          {` · ${callStatusLabel(incomingCall.status)}`}
        </span>
      </div>
      {hasAction ? (
        <div className="cc-call-banner-actions cc-incoming-actions">
          {showOpenCase ? (
            <a className="cc-primary" href={`#/cases/${incomingCall.caseId}`}>
              {t('shell.incoming.openCase')}
            </a>
          ) : (
            <button type="button" className="cc-primary" onClick={onLookup}>
              {t('shell.incoming.lookupCase')}
            </button>
          )}
        </div>
      ) : null}
    </div>
  );
}
