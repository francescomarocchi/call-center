import type { CallState, IncomingCall, PbxStatus } from '../api';

export type StatusTone = 'online' | 'pending' | 'offline' | 'idle';

/** Visual tone of the PBX connection indicator. */
export function statusTone(pbx: PbxStatus | null, offline: boolean): StatusTone {
  if (offline) return 'offline';
  if (!pbx) return 'pending';
  if (pbx.connected) return 'online';
  return pbx.lastError ? 'offline' : 'pending';
}

/** Label of the PBX connection indicator. */
export function statusLabel(pbx: PbxStatus | null, offline: boolean): string {
  if (offline) return 'API offline';
  if (!pbx) return 'Verifica…';
  if (pbx.connected) return 'PBX connesso';
  if (pbx.lastError) return 'PBX offline';
  return 'Connessione…';
}

/**
 * Line state includes both incoming and outgoing calls. It is independent
 * from the PBX connection indicator.
 */
export function lineTone(
  incoming: IncomingCall | null,
  call: CallState | null,
): StatusTone {
  if (incoming) {
    return /^(connected|hold|held)$/i.test(incoming.status) ? 'online' : 'pending';
  }

  if (!call) return 'idle';
  if (call.phase === 'active') return 'online';
  if (call.phase === 'ended') return 'idle';
  return 'pending';
}

export function lineLabel(
  incoming: IncomingCall | null,
  call: CallState | null,
): string {
  if (incoming) {
    return /^(connected|hold|held)$/i.test(incoming.status)
      ? 'Chiamata in ingresso'
      : 'Squillo in ingresso';
  }

  if (!call) return 'Linea libera';

  switch (call.phase) {
    case 'ringing':
      return 'Chiamata in uscita';
    case 'dialing':
      return 'In attesa del destinatario';
    case 'active':
      return 'Chiamata attiva';
    case 'ended':
      return 'Linea libera';
  }
}

export function callStateLabel(state: CallState): string {
  if (state.direction === 'incoming') {
    return state.phase === 'active' ? 'Chiamata in ingresso' : 'Chiamata terminata';
  }

  switch (state.phase) {
    case 'ringing':
      return 'Chiamata in arrivo';
    case 'dialing':
      return 'In attesa del destinatario';
    case 'active':
      return 'Chiamata attiva';
    case 'ended':
      return 'Chiamata terminata';
  }
}

export function callStateDetail(state: CallState): string {
  if (state.direction === 'incoming') {
    return state.phase === 'active'
      ? `Conversazione con ${state.destination} sull'interno ${state.extension}.`
      : 'La chiamata in ingresso è terminata.';
  }

  switch (state.phase) {
    case 'ringing':
      return `Rispondi sull'interno ${state.extension} per collegare ${state.destination}.`;
    case 'dialing':
      return `Sto chiamando ${state.destination}…`;
    case 'active':
      return `Conversazione in corso con ${state.destination}.`;
    case 'ended':
      return 'Il destinatario o l’interno ha chiuso la chiamata.';
  }
}
