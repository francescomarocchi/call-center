export type Theme = 'darcula' | 'light';

const THEME_KEY = 'callcenter.theme';

export function getTheme(): Theme {
  return window.localStorage.getItem(THEME_KEY) === 'light' ? 'light' : 'darcula';
}

export function applyTheme(theme: Theme): void {
  document.documentElement.dataset.theme = theme;
  window.localStorage.setItem(THEME_KEY, theme);
}

applyTheme(getTheme());
