import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage, listCallbacks, nextCase } from './api';
import type { CaseQueue } from './api';
import {
  callbackHint,
  caseStateLabel,
  formatDue,
  formatTime,
  priorityLabel,
} from './labels';
import { navigate } from './routing';
import { useEngineStore } from './store';
import type { CaseItem } from './types';

const FILTERS: Array<{ id: CaseQueue; labelKey: string; hintKey: string; archive?: boolean }> = [
  { id: 'all', labelKey: 'queue.filters.all', hintKey: 'queue.filters.allHint' },
  {
    id: 'claim-not-open',
    labelKey: 'queue.filters.claimNotOpen',
    hintKey: 'queue.filters.claimNotOpenHint',
  },
  {
    id: 'claim-open',
    labelKey: 'queue.filters.claimOpen',
    hintKey: 'queue.filters.claimOpenHint',
  },
  {
    id: 'callback',
    labelKey: 'queue.filters.callback',
    hintKey: 'queue.filters.callbackHint',
  },
  {
    id: 'waiting-claim',
    labelKey: 'queue.filters.waitingClaim',
    hintKey: 'queue.filters.waitingClaimHint',
  },
  {
    id: 'closed',
    labelKey: 'queue.filters.closed',
    hintKey: 'queue.filters.closedHint',
    archive: true,
  },
];

const PRIORITY_SYMBOL: Record<string, string> = {
  High: '▲',
  Normal: '■',
  Low: '●',
};

function stateTone(state: string): string {
  switch (state) {
    case 'ToCallBack':
      return 'cc-badge cc-badge-warn';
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

export function CasesScreen() {
  const { t } = useTranslation();
  const me = useEngineStore((s) => s.me);
  const cases = useEngineStore((s) => s.cases);
  const loadingCases = useEngineStore((s) => s.loadingCases);
  const loadCases = useEngineStore((s) => s.loadCases);
  const companyRevision = useEngineStore((s) => s.companyRevision);
  const busy = useEngineStore((s) => s.incomingCall !== null || s.outboundCall !== null);

  const [queue, setQueue] = useState<CaseQueue>('all');
  const [search, setSearch] = useState('');
  const [callbacks, setCallbacks] = useState<CaseItem[]>([]);
  const [starting, setStarting] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void loadCases({ queue, search });
    }, 250);

    return () => window.clearTimeout(timer);
  }, [queue, search, loadCases, companyRevision]);

  useEffect(() => {
    let active = true;
    const load = () => {
      listCallbacks()
        .then((items) => {
          if (active) {
            setCallbacks(items);
          }
        })
        .catch(() => {
          // Banners are an enhancement; the queue stays usable without them.
        });
    };

    load();
    const timer = window.setInterval(load, 60_000);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, [companyRevision]);

  const mineCount = useMemo(
    () => cases.filter((item) => item.assignedOperatorId === me?.id).length,
    [cases, me?.id],
  );

  const activeFilter = FILTERS.find((item) => item.id === queue) ?? FILTERS[0];

  if (!me) {
    return null;
  }

  async function handleNext() {
    setStarting(true);
    setActionError(null);
    try {
      const next = await nextCase();
      navigate({ name: 'case', id: next.id });
    } catch (error) {
      setActionError(errorMessage(error));
    } finally {
      setStarting(false);
    }
  }

  const caseCountLabel = t(
    queue === 'all' ? 'queue.summary.assignableCases' : 'queue.summary.cases',
    { count: cases.length },
  );
  const mineCountLabel = t('queue.summary.yourCases', { count: mineCount });

  return (
    <>
      <div className="cc-title-row cc-queue-head">
        <div>
          <h1>{t('queue.title')}</h1>
          <p className="cc-muted">
            {caseCountLabel} · {mineCountLabel}
          </p>
        </div>
        <div className="cc-detail-actions">
          <button
            type="button"
            className="cc-primary"
            onClick={() => void handleNext()}
            disabled={starting || busy || (cases.length === 0 && queue !== 'closed')}
            title={
              busy
                ? t('queue.nextCaseTitle.busy')
                : cases.length === 0
                  ? t('queue.nextCaseTitle.empty')
                  : t('queue.nextCaseTitle.openUrgent')
            }
          >
            {starting ? t('common.opening') : t('queue.nextCase')}
          </button>
        </div>
      </div>

      {actionError ? (
        <div className="cc-alert" role="alert">
          <span>{actionError}</span>
        </div>
      ) : null}

      {callbacks.length > 0 ? (
        <div className="cc-callbacks">
          {callbacks.map((item) => {
            const agreed = item.callbackKind === 'Agreed';
            return (
              <article
                key={item.id}
                className={`cc-callback ${agreed ? 'is-agreed' : 'is-mine'}`}
              >
                <div className="cc-callback-main">
                  <strong>
                    {t(
                      agreed ? 'queue.callback.agreed' : 'queue.callback.mine',
                      { time: formatTime(item.callbackAtUtc) },
                    )}
                  </strong>
                  <span className="cc-callback-sub">
                    {item.lastName} {item.firstName} · {callbackHint(item.callbackAtUtc)}
                    {item.externalRef ? ` · ${item.externalRef}` : ''}
                  </span>
                </div>
                <a className="cc-secondary cc-small" href={`#/cases/${item.id}`}>
                  {t('common.open')}
                </a>
              </article>
            );
          })}
        </div>
      ) : null}

      <div className="cc-filters" role="group" aria-label={t('queue.filters.aria')}>
        {FILTERS.map((item) => (
          <button
            key={item.id}
            type="button"
            aria-pressed={queue === item.id}
            className={[
              'cc-filter',
              queue === item.id ? 'is-active' : '',
              item.archive ? 'is-archive' : '',
            ]
              .filter(Boolean)
              .join(' ')}
            title={t(item.hintKey)}
            onClick={() => setQueue(item.id)}
          >
            {t(item.labelKey)}
          </button>
        ))}
      </div>

      <div className="cc-toolbar cc-queue-toolbar">
        <label className="cc-field cc-field-inline">
          <span>{t('queue.searchLabel')}</span>
          <input
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder={t('queue.searchPlaceholder')}
          />
        </label>
        <p className="cc-muted cc-queue-hint">{t(activeFilter.hintKey)}</p>
      </div>

      <div className="cc-table-wrap">
        <table className="cc-table cc-queue-table">
          <colgroup>
            <col style={{ width: '78px' }} />
            <col style={{ width: '158px' }} />
            <col style={{ width: '90px' }} />
            <col style={{ width: '126px' }} />
            <col style={{ width: '118px' }} />
            <col style={{ width: '78px' }} />
            <col style={{ width: '96px' }} />
            <col style={{ width: '104px' }} />
            <col style={{ width: '150px' }} />
            <col style={{ width: '80px' }} />
          </colgroup>
          <thead>
            <tr>
              <th>{t('queue.table.priority')}</th>
              <th>{t('queue.table.client')}</th>
              <th>{t('queue.table.company')}</th>
              <th>{t('queue.table.claim')}</th>
              <th>{t('queue.table.state')}</th>
              <th>{t('queue.table.attempts')}</th>
              <th>{t('queue.table.workshop')}</th>
              <th>{t('queue.table.due')}</th>
              <th>{t('queue.table.inProgress')}</th>
              <th aria-label={t('queue.table.actions')} />
            </tr>
          </thead>
          <tbody>
            {loadingCases ? (
              <tr>
                <td colSpan={10} className="cc-empty">
                  {t('common.loading')}
                </td>
              </tr>
            ) : cases.length === 0 ? (
              <tr>
                <td colSpan={10} className="cc-empty">
                  {queue === 'all' ? (
                    <>
                      <strong>{t('queue.empty.allTitle')}</strong>
                      <p className="cc-muted cc-small-text">{t('queue.empty.allHint')}</p>
                    </>
                  ) : (
                    t('queue.empty.queue')
                  )}
                </td>
              </tr>
            ) : (
              cases.map((item) => {
                const lockedByMe = item.lockedByOperatorId === me.id;
                const lockedByOther =
                  item.lockedByOperatorId !== null && item.lockedByOperatorId !== me.id;
                return (
                  <tr key={item.id} id={`case-${item.id}`}>
                    <td>
                      <span className={`cc-priority is-${item.priority}`}>
                        <span aria-hidden="true">{PRIORITY_SYMBOL[item.priority] ?? '■'}</span>
                        {priorityLabel(item.priority)}
                      </span>
                    </td>
                    <td className="cc-queue-client">
                      <a className="cc-link" href={`#/cases/${item.id}`}>
                        <strong>
                          {item.lastName} {item.firstName}
                        </strong>
                      </a>
                      <small className="cc-muted">{item.externalRef ?? `#${item.id}`}</small>
                    </td>
                    <td>
                      <span className="cc-badge">{item.insuranceCode}</span>
                    </td>
                    <td className="cc-queue-claim">
                      {item.claimStatus === 'Open' ? (
                        <span className="cc-badge cc-badge-ok">
                          ● {item.claimNumber ?? t('queue.claim.open')}
                        </span>
                      ) : (
                        <span className="cc-badge cc-badge-warn">
                          ○ {t('queue.claim.notOpen')}
                        </span>
                      )}
                      <small className="cc-muted">
                        {t('queue.claim.level', { level: item.claimLevel })}
                      </small>
                    </td>
                    <td>
                      <span className={stateTone(item.state)}>
                        {caseStateLabel(item.state)}
                      </span>
                    </td>
                    <td className="cc-num cc-queue-attempts">
                      {t('queue.attempts', {
                        current: item.attemptCount,
                        max: item.maxAttempts,
                      })}
                    </td>
                    <td className="cc-queue-workshop" title={item.workshopName ?? undefined}>
                      {item.workshopDistanceKm === null
                        ? t('common.dash')
                        : t('queue.distance', { distance: item.workshopDistanceKm })}
                    </td>
                    <td className="cc-queue-due">{formatDue(item.dueAtUtc)}</td>
                    <td className="cc-queue-lock">
                      {lockedByMe ? (
                        <span className="cc-badge cc-badge-info">{t('queue.lockedByMe')}</span>
                      ) : lockedByOther ? (
                        <span className="cc-badge cc-badge-danger">
                          {t('queue.lockedBy', {
                            name: item.lockedByOperatorName ?? t('queue.lockedFallback'),
                          })}
                        </span>
                      ) : (
                        <span className="cc-muted">{t('common.dash')}</span>
                      )}
                    </td>
                    <td className="cc-actions">
                      <a className="cc-link" href={`#/cases/${item.id}`}>
                        {queue === 'waiting-claim'
                          ? t('queue.action.claimNumber')
                          : t('queue.action.open')}
                      </a>
                    </td>
                  </tr>
                );
              })
            )}
          </tbody>
        </table>
      </div>
    </>
  );
}
