import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../shared/api';
import { getQueueCatalog, updateQueueAgents } from './api';
import type { PbxExtension, PbxQueue, QueueCatalog } from './api';

function participantOptions(queue: PbxQueue, extensions: PbxExtension[]): PbxExtension[] {
  const options = [...extensions];
  for (const agent of queue.agents) {
    if (!options.some((option) => option.number === agent.number)) {
      options.push({ number: agent.number, name: agent.name });
    }
  }
  return options.sort((a, b) => a.number.localeCompare(b.number, undefined, { numeric: true }));
}

export function QueueSettingsSection() {
  const { t } = useTranslation();
  const [catalog, setCatalog] = useState<QueueCatalog | null>(null);
  const [selectedNumber, setSelectedNumber] = useState('');
  const [selectedAgents, setSelectedAgents] = useState<string[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);

  const applyQueue = useCallback((queue: PbxQueue | undefined) => {
    setSelectedNumber(queue?.number ?? '');
    setSelectedAgents(queue ? queue.agents.map((agent) => agent.number) : []);
  }, []);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    setSaved(false);
    try {
      const next = await getQueueCatalog();
      setCatalog(next);
      // Always keep the selection consistent with what the PBX returned.
      applyQueue(
        next.queues.find((queue) => queue.number === selectedNumber) ?? next.queues[0],
      );
    } catch (loadError) {
      setError(
        t('settings.queues.loadError', { error: errorMessage(loadError) }),
      );
    } finally {
      setLoading(false);
    }
  }, [applyQueue, selectedNumber, t]);

  useEffect(() => {
    void load();
    // Load once on mount; the refresh button repeats the PBX read on demand.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const queue = catalog?.queues.find((item) => item.number === selectedNumber) ?? null;
  const options = queue && catalog ? participantOptions(queue, catalog.extensions) : [];

  function selectQueue(number: string) {
    setSaved(false);
    applyQueue(catalog?.queues.find((item) => item.number === number));
  }

  function toggleAgent(number: string) {
    setSaved(false);
    setSelectedAgents((current) =>
      current.includes(number)
        ? current.filter((item) => item !== number)
        : [...current, number],
    );
  }

  async function save() {
    if (!queue || saving) {
      return;
    }

    setSaving(true);
    setError(null);
    setSaved(false);
    try {
      const updated = await updateQueueAgents(
        queue.number,
        selectedAgents.map((number) => ({
          number,
          // Preserve the skill group already assigned on the PBX; new
          // participants inherit the default (no skill group).
          skillGroup:
            queue.agents.find((agent) => agent.number === number)?.skillGroup ?? null,
        })),
      );
      setCatalog((current) =>
        current
          ? {
              ...current,
              queues: current.queues.map((item) =>
                item.number === updated.number ? updated : item,
              ),
            }
          : current,
      );
      applyQueue(updated);
      setSaved(true);
    } catch (saveError) {
      setError(t('settings.queues.saveError', { error: errorMessage(saveError) }));
    } finally {
      setSaving(false);
    }
  }

  return (
    <section className="cc-card cc-settings-card">
      <div className="cc-title-row">
        <h2>{t('settings.queues.title')}</h2>
        <button
          type="button"
          className="cc-secondary cc-small"
          onClick={() => void load()}
          disabled={loading || saving}
        >
          {loading ? t('settings.queues.refreshing') : t('settings.queues.refresh')}
        </button>
      </div>
      <p className="cc-muted cc-small-text">{t('settings.queues.hint')}</p>

      {error ? (
        <div className="cc-alert" role="alert">
          <span>{error}</span>
        </div>
      ) : null}
      {saved ? (
        <div className="cc-alert cc-alert-success" role="status">
          <span>{t('settings.queues.saved')}</span>
        </div>
      ) : null}

      {loading && !catalog ? (
        <p className="cc-muted">{t('settings.queues.loading')}</p>
      ) : null}

      {!loading && catalog && catalog.queues.length === 0 ? (
        <p className="cc-muted">{t('settings.queues.noQueues')}</p>
      ) : null}

      {queue ? (
        <>
          <div className="cc-settings-grid">
            <label className="cc-field">
              <span>{t('settings.queues.queue')}</span>
              <select
                value={selectedNumber}
                onChange={(event) => selectQueue(event.target.value)}
                disabled={saving}
              >
                {catalog?.queues.map((item) => (
                  <option key={item.id} value={item.number}>
                    {item.number} · {item.name}
                  </option>
                ))}
              </select>
            </label>
          </div>

          <div className="cc-settings-queue-head">
            <span className="cc-field-label">
              {t('settings.queues.participants')}
            </span>
            <span className="cc-muted cc-small-text">
              {t('settings.queues.count', {
                selected: selectedAgents.length,
                total: options.length,
              })}
            </span>
          </div>
          <p className="cc-muted cc-small-text">{t('settings.queues.participantsHint')}</p>

          {options.length === 0 ? (
            <p className="cc-muted">{t('settings.queues.noExtensions')}</p>
          ) : (
            <div className="cc-agent-list">
              {options.map((option) => (
                <label key={option.number} className="cc-agent-option">
                  <input
                    type="checkbox"
                    checked={selectedAgents.includes(option.number)}
                    onChange={() => toggleAgent(option.number)}
                    disabled={saving}
                  />
                  <span className="cc-agent-name">{option.name || option.number}</span>
                  <span className="cc-agent-number">{option.number}</span>
                </label>
              ))}
            </div>
          )}

          {selectedAgents.length === 0 ? (
            <p className="cc-alert cc-alert-warn cc-small-text" role="status">
              {t('settings.queues.emptyWarning')}
            </p>
          ) : null}

          <div className="cc-settings-actions">
            <button
              type="button"
              className="cc-primary"
              onClick={() => void save()}
              disabled={saving || loading}
            >
              {saving ? t('settings.queues.saving') : t('settings.queues.apply')}
            </button>
            <span className="cc-muted cc-small-text">{t('settings.queues.live')}</span>
          </div>
        </>
      ) : null}
    </section>
  );
}
