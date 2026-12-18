import { engineConfig } from '../../shared/lib/config';
import type { RealtimeTransport, RealtimeTransportHandlers } from './realtimeTransport';
import { WebSocketRealtimeTransport } from './websocketRealtimeTransport';

type RealtimeTransportFactory = () => RealtimeTransport;

const transportFactories = new Map<string, RealtimeTransportFactory>([
  ['websocket', () => new WebSocketRealtimeTransport()],
]);

/**
 * Extension point for a future managed notification transport (for example an
 * AWS pub/sub/WebSocket provider). Call before the operator session starts.
 */
export function registerRealtimeTransport(
  name: string,
  factory: RealtimeTransportFactory,
): void {
  transportFactories.set(name.toLowerCase(), factory);
}

function createRealtimeTransport(): RealtimeTransport {
  const factory =
    transportFactories.get(engineConfig.realtimeTransport) ??
    transportFactories.get('websocket');
  return factory ? factory() : new WebSocketRealtimeTransport();
}

let transport: RealtimeTransport | null = null;
let pendingStop: number | null = null;

export function startRealtime(handlers: RealtimeTransportHandlers): void {
  // StrictMode runs setup → cleanup → setup in quick succession. Deferring the
  // teardown lets the second setup cancel it, avoiding a socket close/reopen.
  if (pendingStop !== null) {
    window.clearTimeout(pendingStop);
    pendingStop = null;
  }
  if (!transport) {
    transport = createRealtimeTransport();
  }
  transport.start(handlers);
}

export function stopRealtime(): void {
  if (pendingStop !== null) {
    window.clearTimeout(pendingStop);
  }
  pendingStop = window.setTimeout(() => {
    pendingStop = null;
    transport?.stop();
    transport = null;
  }, 0);
}
