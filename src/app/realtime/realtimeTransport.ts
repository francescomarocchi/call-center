import type { SocketStatus } from '../../shared/types';

export type RealtimeTransportHandlers = {
  onStatus: (status: SocketStatus) => void;
  onMessage: (message: unknown) => void;
};

/**
 * Transport-neutral realtime contract. The local WebSocket transport is the
 * default implementation; a managed push/pub-sub service can be added via
 * registerRealtimeTransport() without touching the store or UI.
 */
export interface RealtimeTransport {
  start(handlers: RealtimeTransportHandlers): void;
  stop(): void;
}
