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
