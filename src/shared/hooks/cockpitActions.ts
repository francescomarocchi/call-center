import { useEffect, useState } from 'react';

export const COCKPIT_HISTORY_SLOT_ID = 'cc-cockpit-history-action';
export const COCKPIT_AGENDA_SLOT_ID = 'cc-cockpit-agenda-action';

/**
 * Pages that own a cockpit action (case call history) or the agenda drawer
 * portal their trigger into a fixed slot in the shell bottom bar so the
 * control stays in the cockpit frame instead of floating over content.
 */
export function useCockpitActionHost(slotId: string): HTMLElement | null {
  const [host, setHost] = useState<HTMLElement | null>(null);

  useEffect(() => {
    setHost(document.getElementById(slotId));
  }, [slotId]);

  return host;
}
