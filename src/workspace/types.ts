export type AgendaStatus =
  | 'todo'
  | 'contacted'
  | 'callback'
  | 'appointment'
  | 'not-interested';

export type Priority = 'alta' | 'normale';

export interface Customer {
  name: string;
  phone: string;
  email: string;
  address: string;
  language: string;
}

export interface Vehicle {
  make: string;
  model: string;
  plate: string;
  year: number;
  color: string;
}

export interface Claim {
  insurer: string;
  policy: string;
  claimNumber: string;
  reportedAt: string;
  damage: string;
  estimate: number;
  deductible: number;
}

export interface BodyShop {
  name: string;
  address: string;
  distanceKm: number;
  nextSlot: string;
  benefits: string[];
}

export interface AgendaCase {
  id: string;
  scheduledAt: string;
  durationMinutes: number;
  priority: Priority;
  status: AgendaStatus;
  customer: Customer;
  vehicle: Vehicle;
  claim: Claim;
  bodyShop: BodyShop;
  notes: string;
  script: string[];
  outcome: string;
}

export interface CallHistoryEntry {
  id: string;
  startedAt: string;
  endedAt: string | null;
  direction: 'inbound' | 'outbound';
  phone: string;
  operator: string;
  extension: string;
  durationSeconds: number;
  answered: boolean;
  outcome: string;
  recordingId: number | null;
}

export interface CallHistoryResponse {
  source: '3cx' | '3cx-report' | 'journal' | 'unavailable';
  phone: string;
  calls: CallHistoryEntry[];
  warning?: string;
}

export interface Operator {
  name: string;
  initials: string;
  extension: string;
  team: string;
  presence: 'available' | 'busy' | 'away';
}
