import type { AgendaStatus } from './types';

export const STATUS_LABEL: Record<AgendaStatus, string> = {
  todo: 'Da contattare',
  contacted: 'Contattato',
  callback: 'Da richiamare',
  appointment: 'Appuntamento',
  'not-interested': 'Non interessato',
};

export function formatTime(iso: string): string {
  return new Intl.DateTimeFormat('it-IT', {
    hour: '2-digit',
    minute: '2-digit',
  }).format(new Date(iso));
}

export function formatLongDate(date = new Date()): string {
  const label = new Intl.DateTimeFormat('it-IT', {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
  }).format(date);
  return label.charAt(0).toUpperCase() + label.slice(1);
}

export function formatShortDate(iso: string): string {
  return new Intl.DateTimeFormat('it-IT', {
    day: '2-digit',
    month: 'short',
  }).format(new Date(iso));
}

export function formatDuration(seconds: number): string {
  if (seconds <= 0) return '—';
  const minutes = Math.floor(seconds / 60);
  const rest = seconds % 60;
  if (minutes === 0) return `${rest}s`;
  return `${minutes}m ${String(rest).padStart(2, '0')}s`;
}

export function formatPhone(value: string): string {
  const digits = value.replace(/\D/g, '');
  if (digits.startsWith('39') && digits.length === 12) {
    const national = digits.slice(2);
    return `+39 ${national.slice(0, 3)} ${national.slice(3, 6)} ${national.slice(6)}`;
  }
  return value;
}

export function formatMoney(value: number): string {
  return new Intl.NumberFormat('it-IT', {
    style: 'currency',
    currency: 'EUR',
    maximumFractionDigits: 0,
  }).format(value);
}

export function isDue(iso: string): boolean {
  return Date.parse(iso) <= Date.now();
}

export function dayPart(iso: string): 'Mattina' | 'Pomeriggio' | 'Sera' {
  const hour = new Date(iso).getHours();
  if (hour < 13) return 'Mattina';
  if (hour < 18) return 'Pomeriggio';
  return 'Sera';
}
