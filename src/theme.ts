export type DialerTheme = 'auto' | 'light' | 'dark';

export const DIALER_THEMES: ReadonlyArray<{ value: DialerTheme; label: string }> = [
  { value: 'auto', label: 'Sistema' },
  { value: 'light', label: 'Chiaro' },
  { value: 'dark', label: 'Scuro' },
];

export function isDialerTheme(value: unknown): value is DialerTheme {
  return value === 'auto' || value === 'light' || value === 'dark';
}
