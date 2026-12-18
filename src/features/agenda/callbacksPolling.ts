import { listCallbacks } from './api';
import type { CaseItem } from '../../shared/types';

type Subscriber = {
  listener: (items: CaseItem[]) => void;
  intervalMs: number;
};

// Shared callbacks poller: Shell's reminder check and the queue banner both
// need the same endpoint. A ref-counted subscriber list + one interval + one
// in-flight request guarantees one GET /cases/callbacks per refresh tick,
// including under React StrictMode's setup/cleanup/setup cycle.
const subscribers = new Map<symbol, Subscriber>();
let timer: number | null = null;
let inFlight: Promise<void> | null = null;
let pendingAgendaRefresh = false;
let visibilityBound = false;
let agendaEventsBound = false;

function refresh(): Promise<void> {
  if (inFlight) {
    return inFlight;
  }

  inFlight = listCallbacks()
    .then((items) => {
      for (const subscriber of subscribers.values()) {
        subscriber.listener(items);
      }
    })
    .catch(() => {
      // Banners/reminders are enhancements; keep the last data on failure.
    })
    .finally(() => {
      inFlight = null;
      if (pendingAgendaRefresh && subscribers.size > 0) {
        pendingAgendaRefresh = false;
        void refresh();
      }
    });
  return inFlight;
}

function onAgendaUpdated(): void {
  if (subscribers.size === 0) {
    return;
  }
  if (inFlight) {
    pendingAgendaRefresh = true;
    return;
  }
  void refresh();
}

function bindAgendaEvents(): void {
  if (agendaEventsBound || typeof window === 'undefined') {
    return;
  }
  window.addEventListener('cc:agenda-updated', onAgendaUpdated);
  agendaEventsBound = true;
}

function unbindAgendaEvents(): void {
  if (!agendaEventsBound || typeof window === 'undefined') {
    return;
  }
  window.removeEventListener('cc:agenda-updated', onAgendaUpdated);
  agendaEventsBound = false;
}

function reschedule(): void {
  if (timer !== null) {
    window.clearInterval(timer);
    timer = null;
  }
  if (subscribers.size === 0 || document.visibilityState === 'hidden') {
    return;
  }

  const interval = Math.max(
    50,
    Math.min(...Array.from(subscribers.values(), (subscriber) => subscriber.intervalMs)),
  );
  timer = window.setInterval(() => {
    void refresh();
  }, interval);
}

function onVisibilityChange(): void {
  if (document.visibilityState === 'visible') {
    void refresh();
  }
  reschedule();
}

function bindVisibility(): void {
  if (visibilityBound || typeof document === 'undefined') {
    return;
  }
  document.addEventListener('visibilitychange', onVisibilityChange);
  visibilityBound = true;
}

function unbindVisibility(): void {
  if (!visibilityBound || typeof document === 'undefined') {
    return;
  }
  document.removeEventListener('visibilitychange', onVisibilityChange);
  visibilityBound = false;
}

export function subscribeCallbacks(
  listener: (items: CaseItem[]) => void,
  intervalMs: number,
): () => void {
  const key = Symbol('callbacks-subscriber');
  subscribers.set(key, { listener, intervalMs });
  bindVisibility();
  bindAgendaEvents();
  if (document.visibilityState !== 'hidden') {
    void refresh();
  }
  reschedule();

  return () => {
    subscribers.delete(key);
    if (subscribers.size === 0) {
      unbindVisibility();
      unbindAgendaEvents();
    }
    reschedule();
  };
}
