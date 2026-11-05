import { createEffect, createSignal } from 'solid-js';
import { isDialerTheme, type DialerTheme } from '../theme';

const DEFAULT_THEME_STORAGE_KEY = 'mycarsafe-dialer:theme';

export interface DialerThemeOptions {
  /** Theme explicitly requested by the host, if any. */
  theme: () => DialerTheme | undefined;
  /** localStorage key used for the selected theme. */
  themeStorageKey?: () => string | undefined;
  onChange?: (theme: DialerTheme) => void;
}

/**
 * Owns the selected theme and its persistence. Kept separate from the dialer
 * controller because it is a UI preference, not call business logic.
 */
export function createDialerTheme(options: DialerThemeOptions) {
  const storageKey = () =>
    (options.themeStorageKey?.() ?? '').trim() || DEFAULT_THEME_STORAGE_KEY;

  const readInitialTheme = (): DialerTheme => {
    if (typeof localStorage !== 'undefined') {
      try {
        const stored = localStorage.getItem(storageKey());
        if (isDialerTheme(stored)) return stored;
      } catch {
        // Ignore blocked storage; fall back to the prop/system preference.
      }
    }
    const requested = options.theme();
    if (isDialerTheme(requested)) return requested;
    return 'auto';
  };

  const persist = (next: DialerTheme) => {
    if (typeof localStorage === 'undefined') return;
    try {
      localStorage.setItem(storageKey(), next);
    } catch {
      // Storage may be blocked; the theme still applies for this session.
    }
  };

  const [theme, setTheme] = createSignal<DialerTheme>(readInitialTheme());

  // A theme explicitly set by the host after mount takes over (and is persisted).
  let previousPropTheme = options.theme();
  createEffect(() => {
    const incoming = options.theme();
    if (incoming === previousPropTheme) return;
    previousPropTheme = incoming;
    if (isDialerTheme(incoming)) {
      setTheme(incoming);
      persist(incoming);
    }
  });

  const chooseTheme = (next: DialerTheme) => {
    if (theme() === next) return;
    setTheme(next);
    persist(next);
    options.onChange?.(next);
  };

  return { theme, chooseTheme };
}
