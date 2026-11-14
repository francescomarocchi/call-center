import { useMemo, useState } from 'react';
import { seedAgenda, operator } from '../workspace/data';
import {
  dayPart,
  formatLongDate,
  formatTime,
  isDue,
  STATUS_LABEL,
} from '../workspace/format';
import { PhoneIcon, ShieldIcon } from '../workspace/icons';
import { usePbxStatus } from '../workspace/useOperatorCall';
import type { AgendaCase, AgendaStatus } from '../workspace/types';
import CaseDetail from './CaseDetail';
import OperatorPromptHost from './OperatorPrompt';
import '../workspace/workspace.css';

const PART_ORDER = ['Mattina', 'Pomeriggio', 'Sera'] as const;

export default function Workspace() {
  const [cases, setCases] = useState<AgendaCase[]>(seedAgenda);
  const [selectedId, setSelectedId] = useState<string | null>(
    seedAgenda[0]?.id ?? null,
  );
  const { pbx, offline } = usePbxStatus();
  const extension = pbx?.extension ?? operator.extension;

  const selected = cases.find((item) => item.id === selectedId) ?? null;
  const ordered = useMemo(
    () =>
      [...cases].sort(
        (left, right) =>
          Date.parse(left.scheduledAt) - Date.parse(right.scheduledAt),
      ),
    [cases],
  );

  const open = cases.filter(
    (item) => item.status === 'todo' || item.status === 'callback',
  ).length;
  const handled = cases.length - open;
  const progress = cases.length ? Math.round((handled / cases.length) * 100) : 0;

  const updateCase = (next: AgendaCase) => {
    setCases((current) =>
      current.map((item) => (item.id === next.id ? next : item)),
    );
  };

  return (
    <div className="cc-app">
      <header className="cc-topbar">
        <div className="cc-brand">
          <span className="cc-brand-mark">
            <ShieldIcon />
          </span>
          <div>
            <strong>MyCarSafe</strong>
            <span>Car Body Center · Postazione operatore</span>
          </div>
        </div>

        <div className="cc-topbar-right">
          <span
            className={`cc-pbx ${
              offline ? 'is-offline' : pbx?.connected ? 'is-online' : 'is-pending'
            }`}
            title={pbx?.lastError ?? 'Stato del collegamento a 3CX'}
          >
            <i />
            {offline
              ? 'BFF offline'
              : pbx?.connected
                ? '3CX connesso'
                : '3CX in verifica'}
          </span>

          <div className="cc-operator">
            <span className="cc-avatar">{operator.initials}</span>
            <div>
              <strong>{operator.name}</strong>
              <span>
                {operator.team} · interno {extension}
              </span>
            </div>
            <span className="cc-presence">
              <i />
              Disponibile
            </span>
          </div>
        </div>
      </header>

      <div className="cc-layout">
        <aside className="cc-agenda" aria-label="Agenda delle chiamate">
          <div className="cc-agenda-head">
            <div>
              <p className="cc-eyebrow">Agenda operatore</p>
              <h1>Chiamate di oggi</h1>
              <p className="cc-date">{formatLongDate()}</p>
            </div>
            <span className="cc-open-count">
              {open}
              <small>aperte</small>
            </span>
          </div>

          <div className="cc-kpis">
            <div>
              <strong>{cases.length}</strong>
              <span>In agenda</span>
            </div>
            <div>
              <strong>{handled}</strong>
              <span>Gestite</span>
            </div>
            <div>
              <strong>{open}</strong>
              <span>Da fare</span>
            </div>
          </div>

          <div
            className="cc-progress"
            role="progressbar"
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={progress}
            aria-label="Avanzamento agenda"
          >
            <i style={{ width: `${progress}%` }} />
          </div>

          <div className="cc-timeline">
            {PART_ORDER.map((part) => {
              const items = ordered.filter(
                (item) => dayPart(item.scheduledAt) === part,
              );
              if (items.length === 0) return null;

              return (
                <section key={part} className="cc-part">
                  <h2>{part}</h2>
                  <div className="cc-slots">
                    {items.map((item) => (
                      <AgendaSlot
                        key={item.id}
                        item={item}
                        active={item.id === selectedId}
                        onSelect={() => setSelectedId(item.id)}
                      />
                    ))}
                  </div>
                </section>
              );
            })}
          </div>

          <p className="cc-agenda-foot">
            <PhoneIcon />
            Le chiamate partono dall’interno{' '}
            <strong>{extension}</strong>
          </p>
        </aside>

        <main className="cc-main">
          {selected ? (
            <CaseDetail
              key={selected.id}
              item={selected}
              operatorExtension={extension}
              onChange={updateCase}
            />
          ) : (
            <div className="cc-empty">
              <span>
                <PhoneIcon />
              </span>
              <h2>Seleziona una chiamata</h2>
              <p>
                Apri una voce dell’agenda per vedere la pratica, chiamare il
                cliente e proporre la riparazione presso il Car Body Center.
              </p>
            </div>
          )}
        </main>
      </div>

      <OperatorPromptHost />
    </div>
  );
}

function AgendaSlot({
  item,
  active,
  onSelect,
}: {
  item: AgendaCase;
  active: boolean;
  onSelect: () => void;
}) {
  const due = isDue(item.scheduledAt) && item.status === 'todo';

  return (
    <button
      type="button"
      className={[
        'cc-slot',
        active ? 'is-active' : '',
        due ? 'is-due' : '',
        item.status === 'not-interested' ? 'is-muted' : '',
      ]
        .filter(Boolean)
        .join(' ')}
      onClick={onSelect}
      aria-current={active ? 'true' : undefined}
    >
      <span className="cc-slot-time">
        <strong>{formatTime(item.scheduledAt)}</strong>
        <em>{item.durationMinutes} min</em>
      </span>

      <span className="cc-slot-card">
        <span className="cc-slot-top">
          <strong>{item.customer.name}</strong>
          {item.priority === 'alta' && (
            <span className="cc-priority">Alta</span>
          )}
        </span>
        <span className="cc-slot-vehicle">
          {item.vehicle.make} {item.vehicle.model}
          <i>·</i>
          {item.vehicle.plate}
        </span>
        <span className="cc-slot-bottom">
          <StatusPill status={item.status} />
          {due && <span className="cc-due">da chiamare ora</span>}
          <span className="cc-slot-id">{item.claim.insurer}</span>
        </span>
      </span>
    </button>
  );
}

function StatusPill({ status }: { status: AgendaStatus }) {
  return (
    <span className={`cc-status cc-status--${status}`}>
      {STATUS_LABEL[status]}
    </span>
  );
}
