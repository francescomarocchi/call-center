export const STATUS_LABELS: Record<string, string> = {
  New: 'Nuova',
  Assigned: 'Assegnata',
  InProgress: 'In lavorazione',
  Closed: 'Chiusa',
};

export const PRIORITY_LABELS: Record<string, string> = {
  Low: 'Bassa',
  Normal: 'Normale',
  High: 'Alta',
};

export const CALL_STATUS_LABELS: Record<string, string> = {
  Dialing: 'Composizione',
  Ringing: 'Squillo',
  Active: 'In corso',
  Held: 'In attesa',
  Ended: 'Terminata',
  Failed: 'Fallita',
};

export const CALL_DISPOSITION_LABELS: Record<string, string> = {
  Answered: 'Risposta',
  Rejected: 'Rifiutata',
  Busy: 'Occupato',
  Missed: 'Persa',
  Abandoned: 'Abbandonata',
  Voicemail: 'Segreteria',
  Failed: 'Fallita',
  Unknown: 'Sconosciuta',
};

export const DIRECTION_LABELS: Record<string, string> = {
  Outbound: 'Effettuata',
  Inbound: 'Ricevuta',
};

export function formatDate(value: string | null | undefined): string {
  if (!value) {
    return '—';
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }
  return new Intl.DateTimeFormat('it-IT', { dateStyle: 'medium' }).format(date);
}

export function formatDateTime(value: string | null | undefined): string {
  if (!value) {
    return '—';
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }
  return new Intl.DateTimeFormat('it-IT', {
    dateStyle: 'short',
    timeStyle: 'short',
  }).format(date);
}

export function formatDuration(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined) {
    return '—';
  }
  const total = Math.max(0, seconds);
  const minutes = Math.floor(total / 60);
  const rest = total % 60;
  return `${minutes}:${String(rest).padStart(2, '0')}`;
}

export const CASE_STATE_LABELS: Record<string, string> = {
  NewContact: 'Nuovo contatto',
  ToCallBack: 'Da richiamare',
  Channeled: 'Canalizzato',
  NotChanneled: 'Non canalizzato',
  NotChannelable: 'Non canalizzabile',
};

export const CLAIM_STATUS_LABELS: Record<string, string> = {
  NotOpen: 'Non aperto',
  Open: 'Aperto',
};

export const CALLBACK_KIND_LABELS: Record<string, string> = {
  Agreed: 'Ricontatto concordato',
  Mine: 'Mio ricontatto',
};

export const OUTCOME_LABELS: Record<string, string> = {
  Channeled: 'Canalizzato',
  NotChanneled: 'Non canalizzato',
  NotChannelable: 'Non canalizzabile',
};

export const CALL_SUMMARY_LABELS: Record<string, string> = {
  DecisionTaken: 'Decisione presa',
  CallbackAgreed: 'Ricontatto concordato',
  NotReached: 'Non raggiunto',
};

export function formatTime(value: string | null | undefined): string {
  if (!value) {
    return '—';
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }
  return new Intl.DateTimeFormat('it-IT', {
    hour: '2-digit',
    minute: '2-digit',
  }).format(date);
}

/** "Oggi 17:00", "Domani", "Tra 2 giorni", "Scaduta 1 giorno fa". */
export function formatDue(value: string | null | undefined): string {
  if (!value) {
    return '—';
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }

  const startOfDay = (input: Date) =>
    new Date(input.getFullYear(), input.getMonth(), input.getDate()).getTime();
  const days = Math.round((startOfDay(date) - startOfDay(new Date())) / 86_400_000);
  const time = formatTime(value);

  if (days === 0) {
    return `Oggi ${time}`;
  }
  if (days === 1) {
    return 'Domani';
  }
  if (days === -1) {
    return 'Ieri';
  }
  if (days > 1 && days <= 7) {
    return `Tra ${days} giorni`;
  }
  if (days < -1) {
    return `Scaduta ${Math.abs(days)} giorni fa`;
  }
  return new Intl.DateTimeFormat('it-IT', { day: '2-digit', month: '2-digit' }).format(date);
}

/** Short hint for the callback banner ("tra 5 min", "in ritardo di 2 min"). */
export function callbackHint(value: string | null | undefined): string {
  if (!value) {
    return '';
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return '';
  }
  const minutes = Math.round((date.getTime() - Date.now()) / 60_000);
  if (minutes <= -60) {
    const hours = Math.round(Math.abs(minutes) / 60);
    return `in ritardo di ${hours} ${hours === 1 ? 'ora' : 'ore'}`;
  }
  if (minutes < 0) {
    return `in ritardo di ${Math.abs(minutes)} min`;
  }
  if (minutes <= 1) {
    return 'adesso';
  }
  if (minutes < 60) {
    return `tra ${minutes} min`;
  }
  const hours = Math.round(minutes / 60);
  return `tra ${hours} ${hours === 1 ? 'ora' : 'ore'}`;
}
