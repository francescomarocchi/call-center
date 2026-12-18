import { type FormEvent, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../shared/api';
import { deleteCallback, listAgenda, updateCallback } from './api';
import { COCKPIT_AGENDA_SLOT_ID, useCockpitActionHost } from '../../shared/hooks/cockpitActions';
import {
  agendaUrgency,
  callbackTime,
  callbackUrgency,
  thresholdsFromMe,
  type CallbackThresholds,
} from './callbackUrgency';
import {
  DEFAULT_AGENDA_REFRESH_SECONDS,
  MAX_NOTE_LENGTH,
  MIN_REFRESH_SECONDS,
  MS_PER_HOUR,
} from '../../shared/lib/constants';
import { callbackHint, callbackKindLabel, formatDue } from '../../shared/lib/labels';
import { useEngineStore } from '../../shared/store';
import type { CaseItem } from '../../shared/types';

export function AgendaDrawer() {
  const { t } = useTranslation();
  const actionHost = useCockpitActionHost(COCKPIT_AGENDA_SLOT_ID);
  const me = useEngineStore((s) => s.me);
  const thresholds = useMemo(() => thresholdsFromMe(me), [me]);
  const refreshMs =
    Math.max(
      MIN_REFRESH_SECONDS,
      me?.agendaRefreshSeconds ?? DEFAULT_AGENDA_REFRESH_SECONDS,
    ) * 1000;
  const [open, setOpen] = useState(false);
  const [focus, setFocus] = useState<{ caseId: number; callbackId: number | null } | null>(
    null,
  );
  const [items, setItems] = useState<CaseItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(false);
  const [now, setNow] = useState(() => Date.now());
  const lastLoadAtRef = useRef(0);
  const hasLoadedRef = useRef(false);

  const load = useCallback(async () => {
    lastLoadAtRef.current = Date.now();
    try {
      const data = await listAgenda();
      setItems(data);
      setError(false);
      setNow(Date.now());
      if (hasLoadedRef.current) {
        // Let the queue callbacks banner and reminder consumers refresh from
        // the same agenda update, whether it came from a poll or a mutation.
        window.dispatchEvent(new Event('cc:agenda-updated'));
      } else {
        hasLoadedRef.current = true;
      }
    } catch {
      setError(true);
    } finally {
      setLoading(false);
    }
  }, []);

  const loadIfStale = useCallback(() => {
    if (Date.now() - lastLoadAtRef.current >= 1000) {
      void load();
    }
  }, [load]);

  // Load once on mount so the dock badge is populated; then poll only while
  // the agenda drawer is actually open and the tab is visible.
  useEffect(() => {
    if (document.visibilityState !== 'hidden') {
      loadIfStale();
    }
  }, [loadIfStale]);

  useEffect(() => {
    if (!open) {
      return;
    }

    let timer: number | null = null;
    const stop = () => {
      if (timer !== null) {
        window.clearInterval(timer);
        timer = null;
      }
    };
    const start = () => {
      stop();
      if (document.visibilityState !== 'hidden') {
        timer = window.setInterval(() => void load(), refreshMs);
      }
    };

    if (document.visibilityState !== 'hidden') {
      loadIfStale();
    }
    start();

    const onVisibility = () => {
      if (document.visibilityState === 'visible') {
        loadIfStale();
        start();
      } else {
        stop();
      }
    };
    document.addEventListener('visibilitychange', onVisibility);
    return () => {
      stop();
      document.removeEventListener('visibilitychange', onVisibility);
    };
  }, [open, load, loadIfStale, refreshMs]);

  // Keep the relative labels and the icon urgency fresh even without reloading.
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), refreshMs);
    return () => window.clearInterval(timer);
  }, [refreshMs]);

  useEffect(() => {
    const refresh = () => {
      if (open && document.visibilityState === 'visible') {
        loadIfStale();
      }
    };
    const refreshNow = () => void load();
    window.addEventListener('focus', refresh);
    window.addEventListener('cc:agenda-changed', refreshNow);
    return () => {
      window.removeEventListener('focus', refresh);
      window.removeEventListener('cc:agenda-changed', refreshNow);
    };
  }, [open, load, loadIfStale]);

  useEffect(() => {
    if (!open) {
      return;
    }

    loadIfStale();
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setOpen(false);
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open, loadIfStale]);

  useEffect(() => {
    const openForCase = (event: Event) => {
      const detail = (
        event as CustomEvent<{ caseId?: number; callbackId?: number | null }>
      ).detail;
      setFocus({
        caseId: detail?.caseId ?? 0,
        callbackId: detail?.callbackId ?? null,
      });
      setOpen(true);
    };
    window.addEventListener('cc:open-agenda', openForCase);
    return () => window.removeEventListener('cc:open-agenda', openForCase);
  }, []);

  const urgency = useMemo(
    () => agendaUrgency(items, now, thresholds),
    [items, now, thresholds],
  );
  const sorted = useMemo(
    () =>
      [...items].sort((a, b) => {
        const left = callbackTime(a) ?? Number.MAX_SAFE_INTEGER;
        const right = callbackTime(b) ?? Number.MAX_SAFE_INTEGER;
        return left - right;
      }),
    [items],
  );
  const overdueCount = items.filter(
    (item) => callbackUrgency(item.callbackAtUtc, now, thresholds) === 'overdue',
  ).length;
  const count = items.length;
  const nextItem = sorted[0] ?? null;

  const status =
    urgency === 'overdue'
      ? t('shell.agenda.overdue', { count: overdueCount })
      : urgency === 'urgent'
        ? t('shell.agenda.urgent', { minutes: thresholds.urgentMinutes })
        : urgency === 'soon'
          ? t('shell.agenda.soon', { minutes: thresholds.warningMinutes })
          : urgency === 'calm'
            ? t('shell.agenda.calm', { minutes: thresholds.warningMinutes })
            : '';

  const trigger = (
    <button
      type="button"
      className={`cc-dock-card cc-agenda-summary is-${urgency}`}
      aria-label={`${t('shell.agenda.open')} · ${t('shell.agenda.count', { count })}`}
      title={status || t('shell.agenda.title')}
      aria-expanded={open}
      aria-controls="cc-agenda-drawer"
      onClick={() => {
        setFocus(null);
        setOpen((current) => !current);
      }}
    >
      <span className="cc-dock-card-head">
        <span className="cc-dock-label">
          <AgendaIcon />
          <span className="cc-agenda-summary-title">{t('shell.agenda.title')}</span>
        </span>
        <span
          className={`cc-agenda-summary-count${
            urgency === 'overdue'
              ? ' is-overdue'
              : urgency === 'urgent' || urgency === 'soon'
                ? ' is-warn'
                : ''
          }`}
          aria-hidden="true"
        >
          {count}
        </span>
      </span>
      {nextItem ? (
        <>
          <strong className="cc-agenda-summary-client">
            {nextItem.lastName} {nextItem.firstName}
          </strong>
          <span className="cc-agenda-summary-when cc-mono">
            {formatDue(nextItem.callbackAtUtc)}
          </span>
          <span className="cc-agenda-summary-kind">
            {nextItem.callbackKind ? `${callbackKindLabel(nextItem.callbackKind)} · ` : ''}
            {callbackHint(nextItem.callbackAtUtc)}
          </span>
        </>
      ) : (
        <span className="cc-agenda-summary-empty cc-muted cc-small-text">
          {t('shell.agenda.empty')}
        </span>
      )}
    </button>
  );

  return (
    <>
      {actionHost ? createPortal(trigger, actionHost) : null}

      {open ? createPortal(
        <div
          className="cc-agenda-overlay"
          role="presentation"
          onMouseDown={(event) => {
            if (event.target === event.currentTarget) {
              setOpen(false);
            }
          }}
        >
          <aside
            id="cc-agenda-drawer"
            className="cc-agenda-drawer"
            role="dialog"
            aria-modal="true"
            aria-labelledby="agenda-title"
          >
            <header className="cc-agenda-head">
              <div>
                <p className="cc-rail-label">{t('shell.agenda.subtitle')}</p>
                <h2 id="agenda-title">{t('shell.agenda.title')}</h2>
              </div>
              <button
                type="button"
                className="cc-link cc-agenda-close"
                aria-label={t('shell.agenda.close')}
                title={t('shell.agenda.close')}
                onClick={() => setOpen(false)}
              >
                ×
              </button>
            </header>

            {status ? (
              <div className={`cc-agenda-status is-${urgency}`} role="status">
                <span className="cc-agenda-status-dot" aria-hidden="true" />
                {status}
              </div>
            ) : null}

            {loading ? (
              <p className="cc-muted">{t('shell.agenda.loading')}</p>
            ) : error ? (
              <div className="cc-alert">{t('shell.agenda.error')}</div>
            ) : sorted.length === 0 ? (
              <div className="cc-agenda-empty">
                <strong>{t('shell.agenda.empty')}</strong>
                <p className="cc-muted cc-small-text">{t('shell.agenda.emptyHint')}</p>
              </div>
            ) : (
              <ul className="cc-agenda-list">
                {sorted.map((item) => (
                  <AgendaItemRow
                    key={`${item.id}:${item.callbackId ?? 'none'}`}
                    item={item}
                    now={now}
                    thresholds={thresholds}
                    autoEdit={
                      focus?.caseId === item.id &&
                      focus.callbackId !== null &&
                      focus.callbackId === item.callbackId
                    }
                    onChanged={load}
                    onOpen={() => setOpen(false)}
                  />
                ))}
              </ul>
            )}
          </aside>
        </div>,
        document.body,
      ) : null}
    </>
  );
}

type AgendaItemRowProps = {
  item: CaseItem;
  now: number;
  thresholds: CallbackThresholds;
  autoEdit?: boolean;
  onChanged: () => Promise<void>;
  onOpen: () => void;
};

function AgendaItemRow({
  item,
  now,
  thresholds,
  autoEdit = false,
  onChanged,
  onOpen,
}: AgendaItemRowProps) {
  const { t } = useTranslation();
  const [editing, setEditing] = useState(false);
  const [confirmingDelete, setConfirmingDelete] = useState(false);
  const [saving, setSaving] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [kind, setKind] = useState<'Agreed' | 'Mine'>(
    item.callbackKind === 'Agreed' ? 'Agreed' : 'Mine',
  );
  const [when, setWhen] = useState(() => toLocalInput(item.callbackAtUtc));
  const [note, setNote] = useState(item.callbackNote ?? '');

  const tone = callbackUrgency(item.callbackAtUtc, now, thresholds);
  const callbackId = item.callbackId;

  function startEdit() {
    setKind(item.callbackKind === 'Agreed' ? 'Agreed' : 'Mine');
    setWhen(toLocalInput(item.callbackAtUtc));
    setNote(item.callbackNote ?? '');
    setError(null);
    setConfirmingDelete(false);
    setEditing(true);
  }

  useEffect(() => {
    if (autoEdit) {
      startEdit();
    }
    // The row is opened directly from a case recall card; only react to the
    // first transition into auto-edit mode.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [autoEdit]);

  async function handleSave(event: FormEvent) {
    event.preventDefault();
    if (!callbackId || !when || saving) {
      return;
    }

    setSaving(true);
    setError(null);
    try {
      await updateCallback(item.id, callbackId, {
        kind,
        callbackAtUtc: new Date(when).toISOString(),
        note: note.trim() || null,
      });
      setEditing(false);
      await onChanged();
      window.dispatchEvent(new Event('cc:agenda-changed'));
    } catch (saveError) {
      setError(errorMessage(saveError));
    } finally {
      setSaving(false);
    }
  }

  async function handleDelete() {
    if (!callbackId || deleting) {
      return;
    }

    setDeleting(true);
    setError(null);
    try {
      await deleteCallback(item.id, callbackId);
      setConfirmingDelete(false);
      await onChanged();
      window.dispatchEvent(new Event('cc:agenda-changed'));
    } catch (deleteError) {
      setError(errorMessage(deleteError));
    } finally {
      setDeleting(false);
    }
  }

  return (
    <li className={`cc-agenda-item is-${tone}`}>
      <div className="cc-agenda-item-top">
        <span
          className={`cc-agenda-kind ${
            item.callbackKind === 'Agreed' ? 'is-agreed' : 'is-mine'
          }`}
        >
          {callbackKindLabel(item.callbackKind)}
        </span>
        <span className="cc-agenda-when">
          <strong>{formatDue(item.callbackAtUtc)}</strong>
          <span>{callbackHint(item.callbackAtUtc)}</span>
        </span>
      </div>

      <div className="cc-agenda-case">
        <strong>
          {item.lastName} {item.firstName}
        </strong>
        <span className="cc-muted">
          <span className="cc-mono">{item.externalRef ?? `#${item.id}`}</span> ·{' '}
          <span className="cc-mono">{item.phone}</span>
        </span>
      </div>

      {editing ? (
        <form className="cc-agenda-edit" onSubmit={handleSave}>
          <label className="cc-field">
            <span>{t('shell.agenda.editKind')}</span>
            <select
              value={kind}
              onChange={(event) => setKind(event.target.value as 'Agreed' | 'Mine')}
            >
              <option value="Agreed">{t('labels.callbackKind.agreed')}</option>
              <option value="Mine">{t('labels.callbackKind.mine')}</option>
            </select>
          </label>

          <label className="cc-field">
            <span>{t('shell.agenda.editWhen')}</span>
            <input
              className="cc-input-mono"
              type="datetime-local"
              value={when}
              onChange={(event) => setWhen(event.target.value)}
              required
            />
          </label>

          <label className="cc-field">
            <span>{t('shell.agenda.editNote')}</span>
            <textarea
              value={note}
              onChange={(event) => setNote(event.target.value)}
              rows={2}
              maxLength={MAX_NOTE_LENGTH}
            />
          </label>

          <div className="cc-agenda-edit-actions">
            <button
              type="button"
              className="cc-secondary cc-small"
              onClick={() => setEditing(false)}
              disabled={saving}
            >
              {t('common.cancel')}
            </button>
            <button
              type="submit"
              className="cc-primary cc-small"
              disabled={saving || !when}
            >
              {saving ? t('common.saving') : t('shell.agenda.saveEdit')}
            </button>
          </div>
        </form>
      ) : (
        <>
          {item.callbackNote ? (
            <p className="cc-agenda-note">
              <span className="cc-muted">{t('shell.agenda.note')}:</span>{' '}
              {item.callbackNote}
            </p>
          ) : null}

          <div className="cc-agenda-item-foot">
            {tone === 'overdue' ? (
              <span className="cc-agenda-overdue">
                ! {t('shell.agenda.overdueLabel')}
              </span>
            ) : (
              <span />
            )}
            <div className="cc-agenda-actions">
              {callbackId ? (
                <button type="button" className="cc-link" onClick={startEdit}>
                  {t('shell.agenda.edit')}
                </button>
              ) : null}
              {callbackId ? (
                <button
                  type="button"
                  className="cc-link cc-link-danger"
                  onClick={() => {
                    setEditing(false);
                    setError(null);
                    setConfirmingDelete(true);
                  }}
                >
                  {t('shell.agenda.delete')}
                </button>
              ) : null}
              <a className="cc-link" href={`#/cases/${item.id}`} onClick={onOpen}>
                {t('shell.agenda.openCase')}
              </a>
            </div>
          </div>

          {confirmingDelete ? (
            <div className="cc-agenda-confirm" role="alert">
              <strong>{t('shell.agenda.confirmDelete')}</strong>
              <p className="cc-muted cc-small-text">
                {t('shell.agenda.confirmDeleteHint')}
              </p>
              <div className="cc-agenda-confirm-actions">
                <button
                  type="button"
                  className="cc-secondary cc-small"
                  onClick={() => setConfirmingDelete(false)}
                  disabled={deleting}
                >
                  {t('common.cancel')}
                </button>
                <button
                  type="button"
                  className="cc-danger-small"
                  onClick={() => void handleDelete()}
                  disabled={deleting}
                >
                  {deleting ? t('common.saving') : t('shell.agenda.confirmDeleteYes')}
                </button>
              </div>
            </div>
          ) : null}
        </>
      )}

      {error ? <div className="cc-alert">{error}</div> : null}
    </li>
  );
}

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function toLocalInput(value: string | null | undefined): string {
  const date = value ? new Date(value) : new Date(Date.now() + MS_PER_HOUR);
  if (Number.isNaN(date.getTime())) {
    return '';
  }
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(
    date.getHours(),
  )}:${pad(date.getMinutes())}`;
}

function AgendaIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="26"
      height="26"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.8"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <rect x="3" y="5" width="18" height="16" rx="2" />
      <path d="M16 3v4M8 3v4M3 11h18" />
      <circle cx="12" cy="16" r="3" />
      <path d="M12 14.6V16l.9.7" />
    </svg>
  );
}
