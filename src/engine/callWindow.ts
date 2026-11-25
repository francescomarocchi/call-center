/**
 * Wireframe A2/11: calls are allowed only inside the configured window.
 * The backend enforces the same window (CallWindow settings); this constant is
 * only used to explain the block before the operator clicks.
 */
export const CALL_WINDOW_START = 9;
export const CALL_WINDOW_END = 20;

export function isCallWindowOpen(now = new Date()): boolean {
  const hour = now.getHours();
  return hour >= CALL_WINDOW_START && hour < CALL_WINDOW_END;
}

export function callWindowLabel(): string {
  return `${CALL_WINDOW_START}:00–${CALL_WINDOW_END}:00`;
}
