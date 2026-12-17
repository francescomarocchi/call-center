import { engineConfig } from './config';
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

export function startRealtime(handlers: RealtimeTransportHandlers): void {
  if (!transport) {
    transport = createRealtimeTransport();
  }
  transport.start(handlers);
}

export function stopRealtime(): void {
  transport?.stop();
  transport = null;
}
