import type { Theme } from '../shared/types/theme';
import { readStringPreference, writePreference } from './preferences';

export type { Theme };

const THEME_KEY = 'theme';
const THEMES = ['darcula', 'light'] as const;

export function getTheme(): Theme {
  return readStringPreference(THEME_KEY, THEMES, 'darcula');
}

export function applyTheme(theme: Theme): void {
  document.documentElement.dataset.theme = theme;
  writePreference(THEME_KEY, theme);
}

applyTheme(getTheme());
