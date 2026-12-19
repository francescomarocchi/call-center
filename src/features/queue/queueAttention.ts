import type { CaseItem } from '../../shared/types';
import { callbackUrgency, type CallbackThresholds } from '../agenda';

export type QueueAttentionUrgency = 'soon' | 'urgent' | 'overdue';

export type QueueRowAttention = {
  caseId: number;
  urgency: QueueAttentionUrgency;
  tone: 'warn' | 'danger';
};

export type QueueAttentionContent = QueueRowAttention & {
  label: string;
};

const URGENCY_RANK: Record<QueueAttentionUrgency, number> = {
  overdue: 3,
  urgent: 2,
  soon: 1,
};

/**
 * Picks the single most important case in the visible queue whose callback
 * is imminent or overdue. Later queue rows are not highlighted; the complete
 * callback schedule belongs to the Agenda ricontatti drawer.
 */
export function findQueueAttention(
  cases: CaseItem[],
  now: number,
  thresholds: CallbackThresholds,
): QueueRowAttention | null {
  let best: QueueRowAttention | null = null;
  let bestRank = 0;
  let bestTime = Number.POSITIVE_INFINITY;

  for (const item of cases) {
    if (!item.callbackAtUtc) {
      continue;
    }
    const urgency = callbackUrgency(item.callbackAtUtc, now, thresholds);
    if (urgency === 'calm') {
      continue;
    }
    const rank = URGENCY_RANK[urgency];
    const time = new Date(item.callbackAtUtc).getTime();
    if (rank > bestRank || (rank === bestRank && time < bestTime)) {
      bestRank = rank;
      bestTime = time;
      best = {
        caseId: item.id,
        urgency,
        tone: urgency === 'soon' ? 'warn' : 'danger',
      };
    }
  }

  return best;
}
