import { useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  CLOCK_TICK_MS,
  DEFAULT_CALLBACK_REFRESH_SECONDS,
  DEFAULT_CALLBACK_URGENT_MINUTES,
  DEFAULT_CALLBACK_WARNING_MINUTES,
  MIN_REFRESH_SECONDS,
} from '../../shared/lib/constants';
import { callbackHint, formatTime } from '../../shared/lib/labels';
import { useEngineStore } from '../../shared/store';
import type { CaseItem } from '../../shared/types';
import {
  callbackUrgency,
  nearestCallbacks,
  subscribeCallbacks,
} from '../agenda';

function sameCallbacks(left: CaseItem[], right: CaseItem[]): boolean {
  if (left === right) {
    return true;
  }
  if (left.length !== right.length) {
    return false;
  }
  for (let index = 0; index < left.length; index += 1) {
    const a = left[index];
    const b = right[index];
    if (
      a.id !== b.id ||
      a.lastName !== b.lastName ||
      a.firstName !== b.firstName ||
      a.externalRef !== b.externalRef ||
      a.callbackAtUtc !== b.callbackAtUtc ||
      a.callbackKind !== b.callbackKind ||
      a.callbackNote !== b.callbackNote
    ) {
      return false;
    }
  }
  return true;
}

/**
 * Queue callback banners own their callbacks subscription and clock so the
 * queue table/cards never re-render on polling or clock ticks.
 */
export function QueueCallbacksBanner() {
  const { t } = useTranslation();
  const companyRevision = useEngineStore((s) => s.companyRevision);
  const warningMinutesRaw = useEngineStore(
    (s) => s.me?.callbackWarningMinutes ?? DEFAULT_CALLBACK_WARNING_MINUTES,
  );
  const urgentMinutesRaw = useEngineStore(
    (s) => s.me?.callbackUrgentMinutes ?? DEFAULT_CALLBACK_URGENT_MINUTES,
  );
  const bannerRefreshSeconds = useEngineStore((s) =>
    Math.max(
      MIN_REFRESH_SECONDS,
      s.me?.callbackBannerRefreshSeconds ?? DEFAULT_CALLBACK_REFRESH_SECONDS,
    ),
  );
  const bannerRefreshMs = bannerRefreshSeconds * 1000;
  const warningMinutes = Math.max(0, warningMinutesRaw);
  const thresholds = useMemo(
    () => ({
      warningMinutes,
      urgentMinutes: Math.min(Math.max(0, urgentMinutesRaw), warningMinutes),
    }),
    [urgentMinutesRaw, warningMinutes],
  );

  const [callbacks, setCallbacks] = useState<CaseItem[]>([]);
  const latestCallbacksRef = useRef<CaseItem[]>([]);
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    return subscribeCallbacks((items) => {
      if (sameCallbacks(latestCallbacksRef.current, items)) {
        return;
      }
      latestCallbacksRef.current = items;
      setCallbacks(items);
      setNow(Date.now());
    }, bannerRefreshMs);
  }, [bannerRefreshMs, companyRevision]);

  useEffect(() => {
    if (callbacks.length === 0) {
      return;
    }
    const timer = window.setInterval(() => setNow(Date.now()), CLOCK_TICK_MS);
    return () => window.clearInterval(timer);
  }, [callbacks.length]);

  const topCallbacks = useMemo(
    () =>
      nearestCallbacks(callbacks).filter(
        (item) => callbackUrgency(item.callbackAtUtc, now, thresholds) !== 'calm',
      ),
    [callbacks, now, thresholds],
  );

  if (topCallbacks.length === 0) {
    return null;
  }

  return (
    <div className="cc-callbacks">
      {topCallbacks.map((item) => {
        const agreed = item.callbackKind === 'Agreed';
        const urgency = callbackUrgency(item.callbackAtUtc, now, thresholds);
        return (
          <article
            key={item.id}
            className={`cc-callback ${agreed ? 'is-agreed' : 'is-mine'}`}
          >
            <div className="cc-callback-main">
              <strong>
                {t(agreed ? 'queue.callback.agreed' : 'queue.callback.mine', {
                  time: formatTime(item.callbackAtUtc),
                })}
              </strong>
              <span className="cc-callback-sub">
                {item.lastName} {item.firstName} ·{' '}
                <span className="cc-mono">{callbackHint(item.callbackAtUtc)}</span>
                {item.externalRef ? (
                  <>
                    {' · '}
                    <span className="cc-mono">{item.externalRef}</span>
                  </>
                ) : null}
                {item.callbackNote ? ` · ${item.callbackNote}` : ''}
              </span>
              <span className={`cc-callback-urgency is-${urgency}`}>
                <span className="cc-callback-urgency-dot" aria-hidden="true" />
                {urgency === 'overdue' ? '! ' : ''}
                {t(
                  urgency === 'overdue'
                    ? 'queue.callback.overdue'
                    : urgency === 'urgent'
                      ? 'queue.callback.urgent'
                      : urgency === 'soon'
                        ? 'queue.callback.soon'
                        : 'queue.callback.onTime',
                  {
                    minutes:
                      urgency === 'urgent'
                        ? thresholds.urgentMinutes
                        : thresholds.warningMinutes,
                  },
                )}
              </span>
            </div>
            <a className="cc-secondary cc-small" href={`#/cases/${item.id}`}>
              {t('common.open')}
            </a>
          </article>
        );
      })}
    </div>
  );
}
