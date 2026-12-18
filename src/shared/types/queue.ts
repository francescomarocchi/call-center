export type CaseQueue =
  | 'all'
  | 'claim-not-open'
  | 'claim-open'
  | 'callback'
  | 'waiting-claim'
  | 'closed'
  // Kept for bookmarked links and the earlier tabs.
  | 'todo'
  | 'progress'
  | 'mine';

export type CaseFilters = {
  queue: CaseQueue;
  search: string;
};
