import { type FormEvent, useEffect, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { LicensePlate } from '../../shared/components';
import { errorMessage } from '../../shared/api';
import { lookupCases } from './api';
import { DEFAULT_SEARCH_MIN_CHARS, MAX_SEARCH_INPUT_LENGTH } from '../../shared/lib/constants';
import { caseStateLabel } from '../../shared/lib/labels';
import { navigate } from '../../shared/lib/routing';
import { useEngineStore } from '../../shared/store';
import type { CaseItem, IncomingCall } from '../../shared/types';

type Props = {
  incomingCall: IncomingCall;
  onClose: () => void;
};

function callerLabel(call: IncomingCall, fallback: string): string {
  const name = [call.firstName, call.lastName].filter(Boolean).join(' ');
  return name || call.callerName || fallback;
}

export function CallerLookupDialog({ incomingCall, onClose }: Props) {
  const { t } = useTranslation();
  const me = useEngineStore((s) => s.me);
  const linkCallCase = useEngineStore((s) => s.linkCallCase);
  const minSearchChars = me?.caseSearchMinChars ?? DEFAULT_SEARCH_MIN_CHARS;

  const [query, setQuery] = useState('');
  const [results, setResults] = useState<CaseItem[]>([]);
  const [searched, setSearched] = useState(false);
  const [loading, setLoading] = useState(false);
  const [openingId, setOpeningId] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && openingId === null) {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose, openingId]);

  if (!me) {
    return null;
  }

  async function handleSearch(event: FormEvent) {
    event.preventDefault();
    const term = query.trim();
    if (term.length < minSearchChars || loading) {
      return;
    }

    setLoading(true);
    setError(null);
    try {
      const items = await lookupCases(term);
      setResults(items);
      setSearched(true);
    } catch (searchError) {
      setError(errorMessage(searchError));
    } finally {
      setLoading(false);
    }
  }

  async function handleOpen(item: CaseItem) {
    setOpeningId(item.id);
    setError(null);
    try {
      if (incomingCall.recordId !== null) {
        await linkCallCase(item.id);
      }
      navigate({ name: 'case', id: item.id });
      onClose();
    } catch (openError) {
      setError(errorMessage(openError));
    } finally {
      setOpeningId(null);
    }
  }

  return createPortal(
    <div
      className="cc-prompt-backdrop"
      role="presentation"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && openingId === null) {
          onClose();
        }
      }}
    >
      <div
        className="cc-prompt cc-lookup"
        role="dialog"
        aria-modal="true"
        aria-labelledby="lookup-title"
      >
        <div className="cc-lookup-head">
          <p className="cc-prompt-head">
            {t('lookup.heading', { company: me.insurance.code })}
          </p>
          <h2 id="lookup-title">{t('lookup.title')}</h2>
          <p className="cc-muted">
            {callerLabel(incomingCall, t('lookup.unknownCaller'))} ·{' '}
            <span className="cc-mono">{incomingCall.phone}</span>
          </p>
        </div>

        <div className="cc-lookup-body">
          <p className="cc-rail-label">{t('lookup.hint')}</p>
          <form className="cc-lookup-form" onSubmit={handleSearch}>
            <input
              value={query}
              onChange={(event) => {
                setQuery(event.target.value);
                setSearched(false);
              }}
              placeholder={t('lookup.placeholder')}
              aria-label={t('lookup.placeholder')}
              maxLength={MAX_SEARCH_INPUT_LENGTH}
              autoFocus
            />
            <button
              type="submit"
              className="cc-primary cc-small"
              disabled={loading || query.trim().length < minSearchChars}
            >
              {loading ? t('common.searching') : t('common.search')}
            </button>
          </form>
          <p className="cc-muted cc-small-text">
            {t('lookup.scope', { company: me.insurance.name })}
          </p>

          {error ? <div className="cc-alert">{error}</div> : null}

          {results.length > 0 ? (
            <div className="cc-lookup-results">
              <p className="cc-rail-label">
                {t('lookup.results', { count: results.length })}
              </p>
              {results.map((item) => (
                <button
                  key={item.id}
                  type="button"
                  className="cc-lookup-result"
                  disabled={openingId !== null}
                  onClick={() => void handleOpen(item)}
                >
                  <span className="cc-lookup-result-main">
                    <strong>
                      {item.lastName} {item.firstName}
                    </strong>
                    <span className="cc-lookup-meta">
                      {item.plate ? (
                        <LicensePlate value={item.plate} size="sm" />
                      ) : (
                        <span>{t('lookup.plateMissing')}</span>
                      )}
                      <span>
                        ·{' '}
                        {item.claimNumber ? (
                          <span className="cc-mono">{item.claimNumber}</span>
                        ) : (
                          t('lookup.claimMissing')
                        )}{' '}
                        · {caseStateLabel(item.state)}
                      </span>
                    </span>
                  </span>
                  <span className="cc-lookup-result-action">
                    {openingId === item.id ? t('lookup.opening') : t('lookup.open')}
                  </span>
                </button>
              ))}
            </div>
          ) : searched && !loading ? (
            <div className="cc-lookup-empty">
              <p className="cc-rail-label">{t('lookup.noResults')}</p>
              <p>{t('lookup.noResultsFor', { query: query.trim() })}</p>
              <div className="cc-script">
                <p className="cc-rail-label">{t('lookup.scriptLabel')}</p>
                <p>
                  {t('lookup.script', {
                    company: me.insurance.name,
                    phone: me.insurance.contactPhone
                      ? t('lookup.scriptPhone', { phone: me.insurance.contactPhone })
                      : '',
                  })}
                </p>
                {!me.insurance.contactPhone ? (
                  <p className="cc-muted cc-small-text">{t('lookup.phoneMissing')}</p>
                ) : null}
              </div>
            </div>
          ) : null}
        </div>

        <div className="cc-lookup-foot">
          <button type="button" className="cc-secondary" onClick={onClose}>
            {t('lookup.close')}
          </button>
        </div>
      </div>
    </div>,
    document.body,
  );
}
