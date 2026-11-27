import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import en from './locales/en';
import it from './locales/it';

const LANGUAGE_KEY = 'callcenter.language';

export const SUPPORTED_LANGUAGES = [
  { code: 'it', short: 'IT', labelKey: 'language.it' },
  { code: 'en', short: 'EN', labelKey: 'language.en' },
] as const;

export type LanguageCode = (typeof SUPPORTED_LANGUAGES)[number]['code'];

function storedLanguage(): LanguageCode | null {
  try {
    const value = window.localStorage.getItem(LANGUAGE_KEY);
    return SUPPORTED_LANGUAGES.some((language) => language.code === value)
      ? (value as LanguageCode)
      : null;
  } catch {
    return null;
  }
}

const initialLanguage = storedLanguage() ?? 'it';

void i18n.use(initReactI18next).init({
  resources: {
    it: { translation: it },
    en: { translation: en },
  },
  lng: initialLanguage,
  fallbackLng: 'it',
  supportedLngs: SUPPORTED_LANGUAGES.map((language) => language.code),
  interpolation: {
    escapeValue: false,
  },
  returnNull: false,
});

function syncDocument(language: string): void {
  document.documentElement.lang = language;
  document.title = i18n.t('app.title');
}

i18n.on('initialized', () => syncDocument(i18n.language));
i18n.on('languageChanged', (language) => {
  try {
    window.localStorage.setItem(LANGUAGE_KEY, language);
  } catch {
    // Storage can be unavailable in private browsing; the session still works.
  }
  syncDocument(language);
});

syncDocument(initialLanguage);

/** Locale used by Intl for dates and numbers. */
export function getLocale(): string {
  return i18n.resolvedLanguage === 'en' ? 'en-GB' : 'it-IT';
}

export default i18n;
