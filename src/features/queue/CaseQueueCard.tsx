import { useTranslation } from 'react-i18next';
import type { CaseQueue } from './api';
import { LicensePlate } from '../../shared/components';
import {
  callbackKindLabel,
  caseStateLabel,
  formatDue,
  priorityLabel,
} from '../../shared/lib/labels';
import type { CaseItem } from '../../shared/types';
import type { QueueAttentionContent } from './queueAttention';

const PRIORITY_SYMBOL: Record<string, string> = {
  High: '▲',
  Normal: '■',
  Low: '●',
};

function stateTone(state: string, callbackTone: string): string {
  switch (state) {
    case 'ToCallBack':
      return `cc-badge ${callbackTone}`;
    case 'Channeled':
      return 'cc-badge cc-badge-ok';
    case 'NotChanneled':
      return 'cc-badge cc-badge-muted';
    case 'NotChannelable':
      return 'cc-badge cc-badge-danger';
    default:
      return 'cc-badge cc-badge-info';
  }
}

type Props = {
  item: CaseItem;
  meId: number;
  queue: CaseQueue;
  maxAttempts: number;
  callbackTone: string;
  callbackHint?: string;
  attention?: QueueAttentionContent;
};

export function CaseQueueCard({
  item,
  meId,
  queue,
  maxAttempts,
  callbackTone,
  callbackHint,
  attention,
}: Props) {
  const { t } = useTranslation();
  const lockedByMe = item.lockedByOperatorId === meId;
  const lockedByOther =
    item.lockedByOperatorId !== null && item.lockedByOperatorId !== meId;
  const owner = lockedByMe ? (
    <span className="cc-badge cc-badge-info">{t('queue.lockedByMe')}</span>
  ) : lockedByOther ? (
    <span className="cc-badge cc-badge-danger">
      {t('queue.lockedBy', {
        name: item.lockedByOperatorName ?? t('queue.lockedFallback'),
      })}
    </span>
  ) : item.assignedOperatorName ? (
    <span className="cc-muted">
      {t('queue.card.assigned', { name: item.assignedOperatorName })}
    </span>
  ) : (
    <span className="cc-muted">{t('common.dash')}</span>
  );

  return (
    <li
      className={`cc-queue-card${attention ? ` is-attention is-${attention.tone}` : ''}`}
      id={`case-${item.id}`}
      title={attention?.label}
    >
      <header className="cc-queue-card-head">
        <div className="cc-queue-card-title">
          <a className="cc-link" href={`#/cases/${item.id}`}>
            <strong>
              {item.lastName} {item.firstName}
            </strong>
          </a>
          <small className="cc-muted cc-mono">{item.externalRef ?? `#${item.id}`}</small>
        </div>
        <span className={`cc-priority is-${item.priority}`}>
          <span aria-hidden="true">{PRIORITY_SYMBOL[item.priority] ?? '■'}</span>
          {priorityLabel(item.priority)}
        </span>
      </header>

      <div className="cc-queue-card-badges">
        <span className="cc-badge">{item.insuranceCode}</span>
        <span
          className={stateTone(item.state, callbackTone)}
          title={callbackHint}
          aria-label={
            callbackHint
              ? `${caseStateLabel(item.state)} — ${callbackHint}`
              : undefined
          }
        >
          {caseStateLabel(item.state)}
        </span>
        {item.claimStatus === 'Open' ? (
          <span className="cc-badge cc-badge-ok">
            ● {item.claimNumber ? (
              <span className="cc-mono">{item.claimNumber}</span>
            ) : (
              t('queue.claim.open')
            )}
          </span>
        ) : (
          <span className="cc-badge cc-badge-warn">
            ○ {t('queue.claim.notOpen')}
          </span>
        )}
      </div>

      <dl className="cc-queue-card-meta">
        <div>
          <dt>{t('queue.card.phone')}</dt>
          <dd>
            <a className="cc-phone" href={`tel:${item.phone}`}>
              {item.phone}
            </a>
          </dd>
        </div>
        <div>
          <dt>{t('queue.card.plate')}</dt>
          <dd>
            {item.plate ? (
              <LicensePlate value={item.plate} size="sm" />
            ) : (
              t('common.dash')
            )}
          </dd>
        </div>
        <div>
          <dt>{t('queue.table.claim')}</dt>
          <dd>{t('queue.claim.level', { level: item.claimLevel })}</dd>
        </div>
        <div>
          <dt>{t('queue.table.attempts')}</dt>
          <dd className="cc-num cc-mono">
            {t('queue.attempts', {
              current: item.attemptCount,
              max: maxAttempts,
            })}
          </dd>
        </div>
        <div>
          <dt>{t('queue.table.workshop')}</dt>
          <dd title={item.workshopName ?? undefined}>
            {item.workshopDistanceKm === null ? (
              t('common.dash')
            ) : (
              <span className="cc-mono">
                {t('queue.distance', { distance: item.workshopDistanceKm })}
              </span>
            )}
            {item.workshopName ? (
              <span className="cc-queue-card-sub"> · {item.workshopName}</span>
            ) : null}
          </dd>
        </div>
        <div>
          <dt>{t('queue.table.due')}</dt>
          <dd className="cc-mono">{formatDue(item.dueAtUtc)}</dd>
        </div>
        <div>
          <dt>{t('queue.card.callback')}</dt>
          <dd>
            {item.callbackAtUtc ? (
              <>
                <span className="cc-mono">{formatDue(item.callbackAtUtc)}</span>
                {item.callbackKind ? (
                  <span className="cc-queue-card-sub">
                    {' '}
                    · {callbackKindLabel(item.callbackKind)}
                  </span>
                ) : null}
              </>
            ) : (
              t('common.dash')
            )}
          </dd>
        </div>
        <div>
          <dt>{t('queue.card.owner')}</dt>
          <dd>{owner}</dd>
        </div>
      </dl>

      <footer className="cc-queue-card-actions">
        <a className="cc-secondary cc-small" href={`tel:${item.phone}`}>
          {t('queue.card.call')}
        </a>
        <a className="cc-primary cc-small" href={`#/cases/${item.id}`}>
          {queue === 'waiting-claim'
            ? t('queue.action.claimNumber')
            : t('queue.action.open')}
        </a>
      </footer>
    </li>
  );
}
